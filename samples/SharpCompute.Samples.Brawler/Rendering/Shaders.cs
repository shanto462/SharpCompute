// Original SharpCompute sample (MIT).
using SharpCompute.Samples.Shared;

namespace SharpCompute.Samples.Brawler.Rendering;

/// <summary>
/// One part of a fighter: a tapered capsule from <see cref="A"/> (radius <see cref="RadiusA"/>) to
/// <see cref="B"/> (radius <see cref="RadiusB"/>), in screen pixels. Within a fighter the part with
/// the highest <see cref="Layer"/> is in front. <see cref="Flags"/> bit 0 marks a detail (an eye, a
/// buckle) that is drawn on top but neither outlined nor counted as body.
/// </summary>
public struct Segment
{
    public Float2 A;
    public Float2 B;
    public float RadiusA;
    public float RadiusB;
    public uint Color;
    public float Layer;
    public int Flags;
}

/// <summary>
/// A fighter as the shader sees it: its segments (<see cref="First"/>, <see cref="Count"/>), the
/// screen box they lie in, its place in the depth order, the ground under it (for its shadow and
/// its reflection) and how white it flashes when hit.
/// </summary>
public struct Puppet
{
    public int MinX;
    public int MinY;
    public int MaxX;
    public int MaxY;
    public int First;
    public int Count;
    public float Depth;
    public float GroundY;
    public float Flash;
    public float ShadowX;
    public float ShadowRadius;
    public float Reflect;
}

/// <summary>A prop or item from the atlas: screen position, frame, flags (bit 0 mirror, bit 1 flash), pixel scale and depth.</summary>
public struct SpriteInstance
{
    public int X;
    public int Y;
    public int Frame;
    public int Flags;
    public int Scale;
    public float Depth;
}

/// <summary>
/// A point light in screen pixels. On the pier the light falls in an ellipse around
/// <see cref="FloorY"/> instead, so a lamp on the wall makes a pool of light on the planks below it.
/// </summary>
public struct LightSource
{
    public Float2 Position;
    public float Radius;
    public float Intensity;
    public Float3 Color;
    public float FloorY;
}

/// <summary>One particle, in world pixels. Spawned by the CPU into a ring buffer; moved by <see cref="StepParticles"/>.</summary>
public struct Particle
{
    public Float2 Position;
    public Float2 Velocity;
    public Float3 Color;
    public float Life;
    public float MaxLife;
    public float Size;
    public float Gravity;
    public float Drag;
}

/// <summary>
/// One character of text: screen position, glyph index (<see cref="PixelFont"/>), packed color,
/// pixel scale. <see cref="Flags"/> bit 0: a neon sign on the back wall (behind the fighters, it
/// glows), not the HUD.
/// </summary>
public struct Glyph
{
    public int X;
    public int Y;
    public int Index;
    public uint Color;
    public int Scale;
    public int Flags;
}

/// <summary>A filled HUD rectangle (health bars and their frames).</summary>
public struct HudRect
{
    public int X;
    public int Y;
    public int W;
    public int H;
    public uint Color;
}

/// <summary>Moves every live particle one frame: gravity, drag, and aging.</summary>
[GeneratedComputeShaderDescriptor]
public readonly partial struct StepParticles(ReadWriteBuffer<Particle> particles, float dt) : IComputeShader
{
    public void Execute()
    {
        Particle p = particles[ThreadIds.X];

        if (p.Life <= 0f)
        {
            return;
        }

        p.Velocity.Y += p.Gravity * dt;
        p.Velocity *= Gpu.Max(0f, 1f - (p.Drag * dt));
        p.Position += p.Velocity * dt;
        p.Life -= dt;
        particles[ThreadIds.X] = p;
    }
}

/// <summary>
/// Renders one frame of Breakwater at 480 × 270, one thread per pixel: the night harbor behind
/// (sky, clouds, moon, skyline, cranes, warehouses, neon, the sea), the wet pier with its
/// reflections and rain rings, the fighters as signed-distance puppets with toon shading and
/// outlines, the props, lamplight, particles, rain, and the HUD.
/// </summary>
[GeneratedComputeShaderDescriptor]
public readonly partial struct RenderScene(
    ReadWriteBuffer<uint> output,
    ReadOnlyBuffer<uint> atlas,
    ReadOnlyBuffer<SpriteInstance> sprites,
    ReadOnlyBuffer<Puppet> puppets,
    ReadOnlyBuffer<Segment> segments,
    ReadOnlyBuffer<LightSource> lights,
    ReadWriteBuffer<Particle> particles,
    ReadOnlyBuffer<Glyph> glyphs,
    ReadOnlyBuffer<HudRect> rects,
    ReadOnlyBuffer<uint> font,
    int cameraX,
    int spriteCount,
    int puppetCount,
    int lightCount,
    int glyphCount,
    int rectCount,
    float time,
    float lightning,
    float fade) : IComputeShader
{
    private const int Width = 480;
    private const int Height = 270;
    private const int FloorTop = 168;
    private const int SectionWidth = 320;
    private const int AtlasWidth = 128;

    public void Execute()
    {
        int x = ThreadIds.X;
        int y = ThreadIds.Y;
        int wx = x + cameraX;
        Float2 p = new((float)x + 0.5f, (float)y + 0.5f);
        bool floor = y >= FloorTop;

        // 1. The scene behind the fighters: albedo, and whether it glows by itself (sky, neon, windows).
        Float3 albedo;
        float emissive;
        float wet = 0f;

        if (floor)
        {
            albedo = Planks(wx, y);
            emissive = 0f;
            wet = Wetness(wx, y);
            albedo *= Shadows(p);
        }
        else
        {
            Float4 back = Backdrop(x, y, wx);
            albedo = back.XYZ;
            emissive = back.W;
        }

        // 2. The fighters and the props in front, whichever is nearest.
        Float4 front = new(0f, 0f, 0f, -1f);

        for (int i = 0; i < puppetCount; i++)
        {
            Puppet q = puppets[i];

            if (x >= q.MinX && x <= q.MaxX && y >= q.MinY && y <= q.MaxY && q.Depth > front.W)
            {
                Float4 c = Cover(q, p);

                if (c.W > front.W)
                {
                    front = c;
                }
            }
        }

        bool spriteGlows = false;

        for (int i = 0; i < spriteCount; i++)
        {
            SpriteInstance s = sprites[i];
            int sx = (x - s.X) / s.Scale;
            int sy = (y - s.Y) / s.Scale;

            if (x >= s.X && y >= s.Y && sx < 16 && sy < 16 && s.Depth > front.W)
            {
                if ((s.Flags & 1) != 0)
                {
                    sx = 15 - sx;
                }

                uint texel = atlas[((((s.Frame / 8) * 16) + sy) * AtlasWidth) + ((s.Frame % 8) * 16) + sx];
                uint alpha = texel >> 24;

                if (alpha != 0u)
                {
                    Float3 c = PixelShading.UnpackRgb(texel);
                    front = new Float4((s.Flags & 2) != 0 ? Gpu.Lerp(c, new Float3(1f, 1f, 1f), 0.7f) : c, s.Depth);
                    spriteGlows = alpha == 128u;
                }
            }
        }

        bool fighter = front.W >= 0f;

        if (fighter)
        {
            albedo = front.XYZ;
            emissive = spriteGlows ? 1f : 0f;
        }

        // 3. Light: the night, the lightning, and every lamp, sign and flash.
        Float3 light = LightAt(p, floor && !fighter);

        if (fighter)
        {
            // The fighters are what the player watches: never lost in the dark.
            light = Gpu.Max(light, new Float3(0.5f, 0.5f, 0.56f)) + (new Float3(0.5f, 0.55f, 0.7f) * lightning);
        }

        Float3 color = Gpu.Lerp(albedo * light, albedo, emissive);

        // 4. The wet pier mirrors the harbor and the fighters, rippled by the rain.
        if (floor && !fighter)
        {
            color = (color * (1f - (wet * 0.35f))) + (Reflection(x, y, p) * wet) + Splash(wx, y);
        }

        // 5. Particles add light where they are (little squares, as pixel art).
        int particleCount = particles.Length;

        for (int i = 0; i < particleCount; i++)
        {
            Particle q = particles[i];

            if (q.Life > 0f)
            {
                float dx = Gpu.Abs((q.Position.X - (float)cameraX) - p.X);
                float dy = Gpu.Abs(q.Position.Y - p.Y);
                float size = q.Size * Gpu.Saturate((q.Life / q.MaxLife) + 0.3f);

                if (dx < size && dy < size)
                {
                    color += q.Color * Gpu.Saturate(q.Life / q.MaxLife) * 1.3f;
                }
            }
        }

        // 6. Rain over everything, the vignette and the fade, then the HUD on top.
        color += Rain(x, y);
        float u = ((float)x / (float)Width) - 0.5f;
        float v = ((float)y / (float)Height) - 0.5f;
        color *= (1f - (((u * u) + (v * v)) * 0.8f)) * fade;

        for (int i = 0; i < rectCount; i++)
        {
            HudRect r = rects[i];

            if (x >= r.X && y >= r.Y && x < r.X + r.W && y < r.Y + r.H)
            {
                color = PixelShading.UnpackRgb(r.Color);
            }
        }

        for (int i = 0; i < glyphCount; i++)
        {
            Glyph g = glyphs[i];

            if (g.Flags == 0 && PixelShading.GlyphCovers(font, g.Index, x - g.X, y - g.Y, g.Scale))
            {
                color = PixelShading.UnpackRgb(g.Color);
            }
        }

        output[(y * Width) + x] = PixelShading.PackRgb(color);
    }

    /// <summary>
    /// The front-most part of a fighter at <paramref name="p"/>: its toon-shaded color and its depth
    /// key, or a key of −1 where the fighter is not. A pixel just outside the body is the outline;
    /// a pixel at the edge of a part that lies over another part is a line between them.
    /// </summary>
    private Float4 Cover(Puppet q, Float2 p)
    {
        float bestLayer = -1f;
        float bestDistance = 0f;
        int bestFlags = 0;
        Float3 bestColor = new(0f, 0f, 0f);
        float nearest = 99f;
        int covering = 0;

        for (int k = q.First; k < q.First + q.Count; k++)
        {
            Segment s = segments[k];
            Float2 ba = s.B - s.A;
            float h = Gpu.Saturate(Gpu.Dot(p - s.A, ba) / Gpu.Max(Gpu.Dot(ba, ba), 0.0001f));
            Float2 offset = p - (s.A + (ba * h));
            float radius = Gpu.Lerp(s.RadiusA, s.RadiusB, h);
            float d = Gpu.Length(offset) - radius;
            bool detail = (s.Flags & 1) != 0;

            if (d < 0f)
            {
                covering += detail ? 0 : 1;

                if (s.Layer > bestLayer)
                {
                    bestLayer = s.Layer;
                    bestDistance = d;
                    bestFlags = s.Flags;
                    bestColor = Shade(PixelShading.UnpackRgb(s.Color), offset / Gpu.Max(radius, 0.5f));
                }
            }
            else if (!detail)
            {
                nearest = Gpu.Min(nearest, d);
            }
        }

        if (bestLayer >= 0f)
        {
            if (bestDistance > -1f && covering >= 2 && (bestFlags & 1) == 0)
            {
                bestColor *= 0.45f;
            }

            bestColor = Gpu.Lerp(bestColor, new Float3(1f, 1f, 1f), q.Flash);
            return new Float4(bestColor, q.Depth + (bestLayer / 32f));
        }

        if (nearest < 1.1f)
        {
            return new Float4(new Float3(0.05f, 0.04f, 0.07f), q.Depth);
        }

        return new Float4(0f, 0f, 0f, -1f);
    }

    /// <summary>Three-tone shading for a capsule: lit from the upper left, dark on the far side.</summary>
    private static Float3 Shade(Float3 color, Float2 across)
    {
        float l = Gpu.Dot(across, new Float2(-0.6f, -0.8f));
        float tone = l > 0.45f ? 1.22f : (l < -0.35f ? 0.68f : 1f);
        return color * tone;
    }

    /// <summary>Darkening from the fighters' shadows on the pier.</summary>
    private float Shadows(Float2 p)
    {
        float shade = 1f;

        for (int i = 0; i < puppetCount; i++)
        {
            Puppet q = puppets[i];

            if (q.ShadowRadius > 0f)
            {
                float dx = (p.X - q.ShadowX) / q.ShadowRadius;
                float dy = (p.Y - q.GroundY) / (q.ShadowRadius * 0.32f);

                if ((dx * dx) + (dy * dy) < 1f)
                {
                    shade = Gpu.Min(shade, 0.45f);
                }
            }
        }

        return shade;
    }

    /// <summary>
    /// The night light at a pixel: cold ambient, lightning, and every light. A light falls on the
    /// pier around its <see cref="LightSource.FloorY"/>, squashed into an ellipse by perspective.
    /// </summary>
    private Float3 LightAt(Float2 p, bool onFloor)
    {
        Float3 light = new Float3(0.13f, 0.14f, 0.22f) + (new Float3(0.55f, 0.6f, 0.8f) * lightning);

        for (int i = 0; i < lightCount; i++)
        {
            LightSource l = lights[i];
            Float2 delta = onFloor ? new Float2(p.X - l.Position.X, (p.Y - l.FloorY) * 2.4f) : p - l.Position;
            float d = Gpu.Length(delta);

            if (d < l.Radius)
            {
                float falloff = 1f - (d / l.Radius);
                light += l.Color * (falloff * falloff * l.Intensity);
            }
        }

        return light;
    }

    /// <summary>
    /// Everything above the pier: the sky and the far harbor where the wall is open or low, else a
    /// warehouse front. The section a pixel is in decides which, from the same hash the game uses.
    /// </summary>
    private Float4 Backdrop(int x, int y, int wx)
    {
        int section = wx / SectionWidth;
        int lx = wx - (section * SectionWidth);
        bool railing = section >= 2 && PixelShading.Hash(section, 0, 71u) >= 0.62f;
        int roof = 62 + (int)(PixelShading.Hash(section, 3, 83u) * 22f);

        if (railing)
        {
            return Harbor(x, y, wx, lx);
        }

        if (y < roof)
        {
            return new Float4(Sky(x, y), 1f);
        }

        return Warehouse(x, y, wx, lx, section, roof);
    }

    /// <summary>The night sky: clouds lit by the moon and the lightning, a far skyline, gantry cranes.</summary>
    private Float3 Sky(int x, int y)
    {
        float t = (float)y / (float)FloorTop;
        Float3 color = Gpu.Lerp(new Float3(0.02f, 0.025f, 0.07f), new Float3(0.1f, 0.07f, 0.16f), t);

        // The moon, low and slow to move.
        Float2 moon = new(390f - ((float)cameraX * 0.03f), 38f);
        float dm = Gpu.Distance(new Float2((float)x, (float)y), moon);
        color += new Float3(0.12f, 0.12f, 0.16f) * Gpu.Saturate(1f - (dm / 60f));
        color = dm < 12f ? new Float3(0.92f, 0.9f, 0.78f) : color;

        // Clouds drifting across, brighter in the lightning.
        float n = Noise(((float)x + ((float)cameraX * 0.1f) + (time * 6f)) * 0.018f, (float)y * 0.05f, 7u) * 0.65f;
        n += Noise(((float)x + ((float)cameraX * 0.1f) + (time * 9f)) * 0.045f, (float)y * 0.11f, 13u) * 0.35f;
        float cloud = Gpu.Smoothstep(0.48f, 0.78f, n) * (1f - (t * 0.6f));
        Float3 cloudColor = new Float3(0.08f, 0.08f, 0.13f) + (new Float3(0.5f, 0.52f, 0.7f) * lightning);
        color = Gpu.Lerp(color, cloudColor, cloud * 0.85f);
        color += new Float3(0.22f, 0.24f, 0.36f) * (lightning * (1f - (t * 0.5f)));

        // The far skyline, a quarter of the camera's speed, with a few lit windows.
        int sx = x + (cameraX / 4);
        int building = sx / 22;
        int top = 92 + (int)(PixelShading.Hash(building, 0, 31u) * 38f);

        if (y >= top)
        {
            color = new Float3(0.035f, 0.035f, 0.06f) + (new Float3(0.08f, 0.08f, 0.12f) * lightning);
            int bx = sx - (building * 22);
            int wy = y - top;

            if (bx > 2 && bx < 19 && (bx % 4) < 2 && (wy % 5) < 3 && wy > 3 && PixelShading.Hash(sx / 4, y / 5, 37u) > 0.78f)
            {
                color = new Float3(0.75f, 0.58f, 0.3f) * (0.6f + (0.4f * PixelShading.Hash(sx / 4, y / 5, 41u)));
            }
        }

        // Gantry cranes at half the camera's speed.
        int cx = x + (cameraX / 2);
        int crane = cx / 300;
        int lx = cx - (crane * 300);
        bool leg = ((lx >= 40 && lx < 44) || (lx >= 96 && lx < 100)) && y >= 60;
        bool boom = lx >= 8 && lx < 230 && y >= 56 && y < 60;
        bool cab = lx >= 70 && lx < 92 && y >= 48 && y < 58;
        bool brace = y >= 60 && y < 140 && lx >= 44 && lx < 96 && Gpu.Abs((float)(lx - 44) - ((float)(y - 60) * 0.65f)) < 1f;
        bool cable = lx == 200 && y >= 60 && y < 90;

        if (leg || boom || cab || brace || cable)
        {
            color = new Float3(0.05f, 0.05f, 0.08f) + (new Float3(0.12f, 0.12f, 0.18f) * lightning);
        }

        // A red warning light on the end of each boom, blinking.
        if (lx >= 226 && lx < 230 && y >= 52 && y < 56 && Gpu.Fract((time * 0.8f) + ((float)crane * 0.37f)) < 0.5f)
        {
            color = new Float3(1f, 0.15f, 0.1f);
        }

        return color;
    }

    /// <summary>An open stretch of pier: the harbor behind a railing, a tall lamp, the moon on the water.</summary>
    private Float4 Harbor(int x, int y, int wx, int lx)
    {
        const int Horizon = 128;
        Float3 color;
        float emissive = 1f;

        if (y < Horizon)
        {
            color = Sky(x, y);
        }
        else
        {
            // The sea: dark, with glints in a column under the moon and the crane lights.
            float depth = (float)(y - Horizon) / (float)(FloorTop - Horizon);
            color = Gpu.Lerp(new Float3(0.02f, 0.035f, 0.07f), new Float3(0.03f, 0.05f, 0.09f), depth);
            float moonX = 390f - ((float)cameraX * 0.03f);
            float column = Gpu.Saturate(1f - (Gpu.Abs((float)x - moonX) / (20f + (depth * 30f))));
            float glint = PixelShading.Hash((x + (int)(time * 7f)) / 3, y, 53u);
            color += new Float3(0.6f, 0.6f, 0.5f) * (glint > 0.93f ? column * 0.45f : 0f);
            color += new Float3(0.15f, 0.17f, 0.25f) * lightning;
        }

        // The tall lamp in the middle of the stretch.
        if (lx >= 158 && lx < 161 && y >= 104)
        {
            color = new Float3(0.12f, 0.12f, 0.14f);
            emissive = 0f;
        }
        else if (lx >= 153 && lx < 166 && y >= 98 && y < 104)
        {
            color = y < 101 ? new Float3(0.15f, 0.14f, 0.16f) : new Float3(1f, 0.88f, 0.6f);
            emissive = y < 101 ? 0f : 1f;
        }

        // The railing: posts every 24 pixels, two rails.
        bool post = (lx % 24) < 3 && y >= 140;
        bool rail = (y >= 144 && y < 147) || (y >= 156 && y < 158);

        if (post || rail)
        {
            color = (post ? new Float3(0.32f, 0.33f, 0.37f) : new Float3(0.42f, 0.42f, 0.46f)) * (y == 144 || y == 156 ? 1.25f : 1f);
            emissive = 0f;
        }

        // The edge of the pier, below the railing.
        if (y >= 162)
        {
            color = new Float3(0.16f, 0.13f, 0.12f);
            emissive = 0f;
        }

        return new Float4(color, emissive);
    }

    /// <summary>A warehouse front: corrugated metal, a rolling door, a neon sign, a lamp, a pipe.</summary>
    private Float4 Warehouse(int x, int y, int wx, int lx, int section, int roof)
    {
        // Each warehouse has its own paint: rust, teal or slate.
        float hue = PixelShading.Hash(section, 4, 89u);
        Float3 paint = hue < 0.33f ? new Float3(0.42f, 0.22f, 0.17f) : hue < 0.66f ? new Float3(0.17f, 0.32f, 0.33f) : new Float3(0.28f, 0.29f, 0.34f);
        int rib = wx % 6;
        Float3 color = paint * (rib < 2 ? 0.78f : rib == 2 ? 1.15f : 1f);
        color *= 0.85f + (0.3f * PixelShading.Hash(wx / 3, y / 24, 97u));
        color *= y > 150 ? 0.75f : 1f;
        float emissive = 0f;

        // The roof's edge.
        if (y < roof + 3)
        {
            color = new Float3(0.14f, 0.13f, 0.16f) * (y == roof ? 1.6f : 1f);
        }

        // A concrete pillar between buildings.
        if (lx < 7)
        {
            color = new Float3(0.22f, 0.21f, 0.23f) * (lx == 6 ? 0.6f : 1f);
        }

        // The rolling door: slats in a dark frame.
        if (lx >= 120 && lx < 206 && y >= 98)
        {
            bool frame = lx < 123 || lx >= 203 || y < 101;
            color = frame ? new Float3(0.1f, 0.09f, 0.1f) : new Float3(0.3f, 0.3f, 0.33f) * ((y % 5) == 0 ? 0.55f : 1f);
        }

        // A pipe along the wall.
        if (y >= 148 && y < 152 && lx >= 7 && (lx < 120 || lx >= 206))
        {
            color = new Float3(0.3f, 0.27f, 0.25f) * (y == 148 ? 1.4f : y == 151 ? 0.6f : 1f);
        }

        // The neon sign: a dark board, a glowing tube around it, the word drawn from the glyph buffer.
        if (lx >= 26 && lx < 98 && y >= 78 && y < 100)
        {
            Float3 neon = Neon(section);
            bool tube = lx == 28 || lx == 95 || y == 80 || y == 97;
            bool on = PixelShading.Hash(section, (int)(time * 8f), 101u) < 0.96f;
            color = tube && on ? neon : new Float3(0.04f, 0.035f, 0.05f);
            emissive = tube && on ? 1f : 0f;

            for (int i = 0; i < glyphCount; i++)
            {
                Glyph g = glyphs[i];

                if (g.Flags == 1 && PixelShading.GlyphCovers(font, g.Index, x - g.X, y - g.Y, g.Scale))
                {
                    color = PixelShading.UnpackRgb(g.Color);
                    emissive = 1f;
                }
            }
        }

        // The lamp on its bracket.
        if (lx >= 262 && lx < 272 && y >= 84 && y < 86)
        {
            color = new Float3(0.12f, 0.12f, 0.13f);
        }
        else if (lx >= 266 && lx < 278 && y >= 86 && y < 91)
        {
            bool glass = y >= 88;
            color = glass ? new Float3(1f, 0.86f, 0.58f) : new Float3(0.16f, 0.15f, 0.16f);
            emissive = glass ? 1f : 0f;
        }

        return new Float4(color, emissive);
    }

    /// <summary>The color of a section's neon: the same choice as the game's <c>Stage.SignColorAt</c>.</summary>
    private static Float3 Neon(int section)
    {
        int c = (int)(PixelShading.Hash(section, 2, 79u) * 4f) & 3;
        return c == 0 ? new Float3(1f, 0.3f, 0.65f) : c == 1 ? new Float3(0.3f, 0.9f, 1f) : c == 2 ? new Float3(0.45f, 1f, 0.5f) : new Float3(1f, 0.72f, 0.25f);
    }

    /// <summary>Wet planks running along the pier, in rows that a lamp's pool can light.</summary>
    private static Float3 Planks(int wx, int y)
    {
        int v = y - FloorTop;
        int row = v / 8;
        int ly = v - (row * 8);

        if (ly == 0)
        {
            return new Float3(0.03f, 0.028f, 0.035f);
        }

        int joint = (wx + (int)(PixelShading.Hash(row, 0, 61u) * 96f)) % 96;

        if (joint == 0)
        {
            return new Float3(0.04f, 0.035f, 0.04f);
        }

        float board = 0.85f + (0.3f * PixelShading.Hash(row, (wx + (int)(PixelShading.Hash(row, 0, 61u) * 96f)) / 96, 67u));
        float grain = PixelShading.Hash(wx >> 2, y, 59u) * 0.08f;
        Float3 color = (new Float3(0.3f, 0.23f, 0.19f) * board) + new Float3(grain, grain * 0.8f, grain * 0.6f);
        return color * (ly == 1 ? 1.2f : ly == 7 ? 0.7f : 1f);
    }

    /// <summary>How wet the pier is here: a sheen everywhere, puddles here and there.</summary>
    private static float Wetness(int wx, int y)
    {
        float v = (float)(y - FloorTop);
        float puddle = Noise((float)wx * 0.025f, v * 0.07f, 19u);
        return 0.22f + (Gpu.Smoothstep(0.52f, 0.62f, puddle) * 0.55f);
    }

    /// <summary>
    /// What the wet pier mirrors at a pixel: the backdrop above the wall's foot, and each fighter
    /// upside down below its own feet, both wobbling with the ripples.
    /// </summary>
    private Float3 Reflection(int x, int y, Float2 p)
    {
        float v = (float)(y - FloorTop);
        float ripple = (Gpu.Sin(((float)y * 0.9f) + (time * 5f)) * 0.9f) + (Gpu.Sin(((float)y * 0.37f) - (time * 3.1f)) * 0.7f);
        int rx = Gpu.Clamp(x + (int)ripple, 0, Width - 1);
        int ry = (2 * FloorTop) - y - 1;
        Float3 mirrored = new(0f, 0f, 0f);

        if (ry >= 0)
        {
            Float4 back = Backdrop(rx, ry, rx + cameraX);
            Float3 lit = back.XYZ * LightAt(new Float2((float)rx + 0.5f, (float)ry + 0.5f), false);
            mirrored = Gpu.Lerp(lit, back.XYZ, back.W) * (1f - (v / 120f));
        }

        Float4 best = new(0f, 0f, 0f, -1f);

        for (int i = 0; i < puppetCount; i++)
        {
            Puppet q = puppets[i];
            float below = p.Y - q.GroundY;

            if (q.Reflect > 0f && below > 0f && below < 90f)
            {
                Float2 m = new(p.X + ripple, q.GroundY - below);

                if (m.X >= (float)q.MinX && m.X <= (float)(q.MaxX + 1) && m.Y >= (float)q.MinY && m.Y <= (float)(q.MaxY + 1))
                {
                    Float4 c = Cover(q, m);

                    if (c.W > best.W)
                    {
                        best = new Float4(c.XYZ * (0.7f * (1f - (below / 90f))), c.W);
                    }
                }
            }
        }

        return best.W >= 0f ? best.XYZ : mirrored * 0.8f;
    }

    /// <summary>Raindrops landing on the pier: small rings that open and fade.</summary>
    private Float3 Splash(int wx, int y)
    {
        int v = y - FloorTop;
        int cx = wx / 12;
        int cy = v / 6;
        float h = PixelShading.Hash(cx, cy, 91u);

        if (h > 0.12f)
        {
            return new Float3(0f, 0f, 0f);
        }

        float phase = Gpu.Fract((time * 1.4f) + (h * 23f));
        float px = (float)(wx - (cx * 12)) - 6f;
        float py = ((float)(v - (cy * 6)) - 3f) * 2f;
        float ring = Gpu.Abs(Gpu.Sqrt((px * px) + (py * py)) - (phase * 5f));
        return ring < 0.7f && phase < 0.7f ? new Float3(0.3f, 0.35f, 0.45f) * ((1f - (phase / 0.7f)) * 0.35f) : new Float3(0f, 0f, 0f);
    }

    /// <summary>Slanted streaks of rain in two layers, the near one faster and brighter, lit by the lightning.</summary>
    private Float3 Rain(int x, int y)
    {
        float amount = 0f;

        // Far rain: thin, dense.
        float u = (float)x + ((float)y * 0.22f) + ((float)cameraX * 0.5f);
        int column = (int)Gpu.Floor(u / 4f);
        float across = u - ((float)column * 4f);
        float h = PixelShading.Hash(column, 0, 5u);

        if (across < 1f && PixelShading.Hash(column, 1, 9u) > 0.55f)
        {
            float head = (Gpu.Fract((time * (1.3f + (h * 0.5f))) + h) * 320f) - 30f;
            float along = head - (float)y;

            if (along >= 0f && along < 9f)
            {
                amount += 0.07f * (1f - (along / 9f));
            }
        }

        // Near rain: long, sparse.
        float u2 = (float)x + ((float)y * 0.3f) + ((float)cameraX * 1.2f);
        int column2 = (int)Gpu.Floor(u2 / 9f);
        float across2 = u2 - ((float)column2 * 9f);
        float h2 = PixelShading.Hash(column2, 0, 17u);

        if (across2 < 1f && PixelShading.Hash(column2, 1, 23u) > 0.7f)
        {
            float head = (Gpu.Fract((time * (2.1f + (h2 * 0.6f))) + h2) * 360f) - 40f;
            float along = head - (float)y;

            if (along >= 0f && along < 16f)
            {
                amount += 0.12f * (1f - (along / 16f));
            }
        }

        return new Float3(0.55f, 0.62f, 0.8f) * (amount * (1f + (lightning * 2.5f)));
    }

    /// <summary>Smooth value noise in about 0..1, from <see cref="PixelShading.Hash"/> at lattice points.</summary>
    private static float Noise(float x, float y, uint seed)
    {
        float fx = Gpu.Floor(x);
        float fy = Gpu.Floor(y);
        int ix = (int)fx;
        int iy = (int)fy;
        float tx = x - fx;
        float ty = y - fy;
        tx = tx * tx * (3f - (2f * tx));
        ty = ty * ty * (3f - (2f * ty));
        float a = PixelShading.Hash(ix, iy, seed);
        float b = PixelShading.Hash(ix + 1, iy, seed);
        float c = PixelShading.Hash(ix, iy + 1, seed);
        float d = PixelShading.Hash(ix + 1, iy + 1, seed);
        return Gpu.Lerp(Gpu.Lerp(a, b, tx), Gpu.Lerp(c, d, tx), ty);
    }
}

/// <summary>
/// Scales the native-resolution frame up by a whole number into the window's texture, with black
/// borders, so pixel art stays crisp (one source pixel becomes an exact <c>scale × scale</c> block).
/// </summary>
[GeneratedComputeShaderDescriptor]
public readonly partial struct UpscaleFrame(ReadWriteBuffer<uint> source, int sourceWidth, int sourceHeight, int scale, int originX, int originY) : IComputeShader<Float4>
{
    public Float4 Execute()
    {
        int x = ThreadIds.X - originX;
        int y = ThreadIds.Y - originY;

        if (x < 0 || y < 0)
        {
            return new Float4(0f, 0f, 0f, 1f);
        }

        int sx = x / scale;
        int sy = y / scale;

        if (sx >= sourceWidth || sy >= sourceHeight)
        {
            return new Float4(0f, 0f, 0f, 1f);
        }

        return new Float4(PixelShading.UnpackRgb(source[(sy * sourceWidth) + sx]), 1f);
    }
}
