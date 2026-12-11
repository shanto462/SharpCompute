#!/usr/bin/env bash
# Breakwater: a side-scrolling brawler on a harbor pier at night, drawn by SharpCompute compute
# shaders: the fighters are jointed puppets of capsules rendered as signed distance fields, with
# toon shading, outlines and reflections in the wet planks; rain, lamps, neon and lightning too,
# and GPU-synthesized sound.
#   arrows or WASD move · Z or J attack (chain a combo) · X, K or Space jump (attack in the air:
#   flying kick) · C or L special · walk into a reeling enemy to grab it · R restart · M mute ·
#   P pause · Esc quit
#
#   scripts/demo-breakwater.sh                 # play
#   scripts/demo-breakwater.sh --demo          # watch the pilot play
#   scripts/demo-breakwater.sh --mute          # no sound
#   scripts/demo-breakwater.sh --headless      # no window: PNG frames to demo-output/breakwater/
#   scripts/demo-breakwater.sh --check-stage   # prove the pilot clears the pier (no GPU)
source "$(dirname "$0")/_common.sh"
build samples/SharpCompute.Samples.Brawler
if [[ "${1:-}" == "--headless" ]]; then
  shift
  mkdir -p demo-output/breakwater
  step "Breakwater: headless frames"
  run_project samples/SharpCompute.Samples.Brawler --headless --frames demo-output/breakwater "$@"
  open_result demo-output/breakwater
else
  step "Breakwater (Esc or close the window to exit)"
  run_project samples/SharpCompute.Samples.Brawler "$@"
fi
