# Vehicle update

Choose **Vehicles**, use the arrows or A and D to browse, then select a car. Gamepads use the D-pad and south button. The locked vehicle previews show the required finish. A new profile starts in the Lexus.

| Vehicle | Available after | Speed cap | Acceleration | Braking | Steering | Lateral grip | Shift time |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Lexus IS 500 | Start | 80 mph | 10.7 m/s² | 15 m/s² | 100% | 100% | 100 ms |
| Mercedes-AMG C 63 S | Finish Level 2 | 86 mph | 11.6 m/s² | 16.5 m/s² | 110% | 112% | 80 ms |
| Dodge Viper | Finish Level 3 | 92 mph | 12.5 m/s² | 18 m/s² | 120% | 124% | 60 ms |
| Lamborghini Revuelto | Finish ??? | 132 mph | 21.5 m/s² | 31 m/s² | 120% | 215% | 28 ms |

These are arcade settings relative to the original handling. The shared controller and transmission use `VehicleSpec.cs`. Traffic retains its original sprite. Level rules and medal targets are identical for all vehicles.

## Times and medals

Timing starts with the first throttle input and stops when the automatic finish takes control. Each level has a separate best for each vehicle. Any qualifying finish earns at least bronze.

| Level | Gold | Silver |
| --- | ---: | ---: |
| 1 | 1:18 | 1:32 |
| 2 | 1:20 | 1:40 |
| 3 | 1:41 | 1:52 |
| 4 | 2:48 | 3:21 |

Admin access is temporary. **Leave admin** restores the last normal selection, disables noclip and returns to Standard. Admin, noclip, test input and mid-run recovery prevent new rally records, medals and unlocks for that run. Retrying from the checkpoint in **???** counts as practice. Start the level from the menu for a fresh attempt.

**Start → Modifiers** offers randomized obstacles, a time limit set to the silver target, a one-second off-road allowance and Level 2 lightning. The default uses the authored layout and original timers, with lightning on. Retrying preserves the current layout. Returning to the menu and starting a randomized stage rolls a new one.

## Engine recordings

The game reads 48 kHz mono PCM loops from `Assets/Redline/Resources/EngineAudio/<vehicle key>/`. Under sustained hard acceleration, each audible upshift follows 0.3 seconds on the limiter. The Lexus uses its limiter clip. The AMG and Viper pulse their own recordings. Holding full throttle at the speed cap continues through progressively longer simulated gears. Easing off returns to the quieter cruising register. This changes only the sound. The RPM labels are estimated tuning anchors. Where idle or steady revs were missing, sections of the same vehicle's pull were retuned, with wind filtered and loop ends crossfaded. No synthesized engine layers were added.

| Key | Supplied source | Recordings |
| --- | --- | --- |
| LexusIS500 | [Lexus IS 500](https://www.youtube.com/shorts/pMJB2K3809Y) | 8 RPM loops and the limiter from 1.868–2.259 s |
| AMGC63S | [Mercedes-AMG C 63 S](https://www.youtube.com/shorts/P9oGnAiPOQI) | 9 RPM loops from the first 8 s |
| DodgeViper | [Dodge Viper](https://www.youtube.com/shorts/ybtzMuZuTqM) | 8 RPM loops from 0.012–1.365 and 6.52–9.948 s, with shift pops and outro excluded |
| Revuelto | [Lamborghini Revuelto](https://www.youtube.com/shorts/aiW1e--LSAM) | 12 RPM loops and a limiter |

For a future recording, use `rpm_NNNN.wav` and import as Decompress On Load. A vehicle with a recorded limiter uses `limiter.wav`. The old Hellcat material at the root of EngineAudio is separate from the vehicle banks.

## Vehicle artwork

OpenAI ImageGen created the three transparent sprites from the supplied photos and the fourth image as the style reference. Each request used this common instruction followed by the matching vehicle text.

> Generate ONE transparent PNG game sprite, tall portrait canvas approx 900x1800. First reference is the specific vehicle and livery to depict. Second is only the strict camera angle, proportions in frame, lighting and rendering style reference. Match second's perfectly perpendicular orthographic 90 degree straight down bird's eye view from directly overhead, nose pointing straight UP, trunk at bottom. Center entire car, both mirrors, bumpers and wing intact, nearly fills canvas height, tiny clear border, width about 44% of car length. Highly polished detailed smoothly antialiased top down racing sprite, realistic glossy shading, crisp reflections, panel lines, dark glass, contained lights. Absolutely no floor, no cast shadows, no halos, no ground, no labels or text. Do not copy the reference Charger's model, patterns or paint. Subject:

### `Assets/Redline/Resources/LexusIS500.png`

> Lexus IS 500 F Sport four-door sedan. Match photo 1's metallic plum-magenta paint, gloss black hood with magenta fender borders, sharp slim Lexus LED headlights, side mirrors, black grille, black full width raised rear wing, dark tinted windows, magenta roof, connected red rear light bar. No stripes.

### `Assets/Redline/Resources/AMGC63S.png`

> Mercedes AMG C 63 S W205 sedan. Glossy obsidian black paint, graphite and silver specular highlights sculpting the long twin-rib AMG hood, silver star, vertical grille slats at very front, precise white LED headlamp contours, dark panoramic glass roof, flared fenders, understated lip spoiler. No stripes.

### `Assets/Redline/Resources/DodgeViper.png`

> Dodge Viper ACR coupe, white pearl paint, very long vented hood, hood scoop, double bubble short roof, large raised black ACR rear wing above tail, flaring rear haunches. The photo's asymmetric wide black stripe down the middle and thin red stripe alongside on viewer's right.
