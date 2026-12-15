# Unity rally prototype

Four nighttime rally levels. Start in a Lexus IS 500, finish Level 2 to unlock the Mercedes-AMG C 63 S, and finish Level 3 to unlock the Dodge Viper. See the [garage and records guide](VEHICLES.md) for tuning, medal targets, engine clips and artwork.

Level 1 follows a winding 2.38 km road with sharp bends and return hairpins. Level 2, **The Storm**, follows a 1.86 km road. Watch for falling pylons, braking traffic and the tunnel walls. The storm grows stronger after the tunnel. Turning off lightning leaves the wreckage in place from the start. Level 3 is a timed pass with 30 gates. Avoid oil spills and solid obstacles.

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
| Info (menu or paused) | I | Y |
| Recover onto road | R | |
| Track overview | Tab | |
| Mute | M | |

## Source and validation

Game source and prepared art/audio are under `Assets/Redline`. Project settings and package versions are included. Unity caches, generated builds, local recordings, and downloaded tool dependencies are excluded.

`Tools/Audio` contains the legacy engine preparation tools and offline audio checks. Each playable vehicle now uses a separate bank in `Assets/Redline/Resources/EngineAudio`. The game needs no Python installation.

Opt-in player verification modes:

- `--garage-check <output-directory>` checks progression, admin isolation, recording banks, randomized stages and Level 2 lightning.
- `--redline-check <output-directory>` checks the car, dashboard, audio, and original circuit.
- `--rally-check <output-directory>` checks menus, the stage start, pause, hazards, recovery and the automatic finish.
- `--rally-drive-check`, `--storm-drive-check` and `--level3-drive-check` take an output directory, drive the respective route and record RPM telemetry. Use `--test-vehicle 0` through `3` for a temporary test car and `--layout-seed 42` for a reproducible layout. Seed 0 uses the authored course.
- `--lights-check <output-directory> --test-intros --capture-world` checks camera alignment, storm damage, tunnel acoustics and restarts.
- `--void-check <output-directory> --test-catch` checks the fourth level, its checkpoint and audio restoration.
- `--road-profile-check <output-directory>` compares nearest-road calculations with the original full scan, samples 150 rendered frames per level and checks track cleanup. Enable Frame Timing Stats in a profiling build for timing counters. A counter with no samples is unavailable.

The original pursuit component remains archived in `RoadEntity.cs`. Its runtime dependencies are preserved in the pre-storm checkpoint. The legacy Level 2 identifiers and drive-check alias remain for compatibility.
