# Unity rally prototype

Three nighttime rally levels with road hazards and an automatic tunnel finish. Start in a Lexus IS 500, finish Level 2 to unlock the Mercedes-AMG C 63 S, and finish Level 3 to unlock the Dodge Viper. See the [garage and records guide](VEHICLES.md) for tuning, medal targets, engine clips and artwork.

Level 1 follows a winding 2.38 km road with sharp bends and return hairpins. Level 2 adds oncoming traffic and intermittent lightning. Level 3 is a timed pass with 30 gates. Avoid oil spills and solid obstacles.

Return to the paved shoulder within two seconds of going off-road to avoid a crash. Strict shoulders reduces that window to one second.

## Open and play

1. Open this folder in Unity Hub with **Unity 6000.3.21f1**.
2. Open `Assets/Scenes/RedeyeCircuit.unity` and press **Play**.
3. Choose **Vehicles** to browse the garage or **Start** to pick a level and review best times. The stage clock begins with the first gas input.

The road, car, menu, and atmosphere are created at runtime, so the edit-mode scene is intentionally minimal. The original circuit is available in the driving checks.

## Controls

| Action | Keyboard | Controller |
| --- | --- | --- |
| Accelerate | W / Up arrow | Right trigger |
| Brake / reverse | S / Down arrow | Left trigger |
| Steer | A/D / Left/Right arrows | Left stick |
| Handbrake | Space | South button |
| Pause | Escape | Start |
| Recover onto road | R | |
| Track overview | Tab | |
| Mute | M | |

## Source and validation

Game source and prepared art/audio are under `Assets/Redline`. Project settings and package versions are included. Unity caches, generated builds, local recordings, and downloaded tool dependencies are excluded.

`Tools/Audio` contains the legacy engine preparation tools and offline audio checks. Each playable vehicle now uses a separate bank in `Assets/Redline/Resources/EngineAudio`. The game needs no Python installation.

Opt-in player verification modes:

- `--garage-check <output-directory>` checks progression, admin isolation, recording banks, randomized stages and Level 2 lightning.
- `--redline-check <output-directory>` checks the car, dashboard, audio, and original circuit.
- `--rally-check <output-directory>` checks the stage start, hazards, fog, pace notes, and tunnel finish.
- `--rally-drive-check`, `--griefer-drive-check` and `--level3-drive-check` take an output directory, drive the respective route and record RPM telemetry. Use `--test-vehicle 0`, `1` or `2` for a temporary test car and `--layout-seed 42` for a reproducible layout. Seed 0 uses the authored course.

The checks cover a complete drive of the route, the restricted-zone countdown, road-hazard effects, pause, entity capture and the automatic tunnel finish. Sustained audio was checked across a 91-second acceleration, shift, hold, lift, and reapplication sequence.

Entity distance grows redder and shakes with proximity. Camera shake and continuous distorted audio increase nearby. Solid road-obstacle collisions explode the car and end the run.
