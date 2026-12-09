---
name: stylized-fire
description: Build a stylized (cartoon / toon / painterly) particle fire in Unity URP — opaque red and orange flame-tongue bands, a low hot additive core, soft smoke, embers and a flickering light — from one HLSL noise-dissolve shader and a code-built prefab, with one size control (1 m campfire to 4 m inferno), a strength 0–1 grow-in / die-out control and a pooled variant for many fires (spreading fronts, oil pools, burning bodies). Also covers recolouring it (green, blue, purple fire, colour shifts that rise from the base), lighting a cozy night campfire scene and capturing it offscreen at 2× for a social clip. Use whenever someone wants stylized, cartoon, toon or "not realistic" fire, a campfire, torch, burning ground or fire front in Unity, says their fire looks like "cut paper", "cellophane", "candles", "confetti", "popcorn" or "plasticky", asks how to make fire with Shader Graph and particles, or wants a cozy fireside shot — even if they only say "make the fire look better".
---

# Stylized fire (Unity URP)

A cartoon fire that reads as **solid colour bands with a hot base**, not as glowing additive soup and not as cut-out cards.
Ready-to-use code is in `unity/` (drop the folder into `Assets/StylizedFire/`, run
`Tools ▸ Stylized Fire ▸ Rebuild Prefab`, then `Resources.Load<GameObject>("StylizedFire")`).

| File | What it is |
| --- | --- |
| `unity/Shaders/StylizedFire.shader` | one particle shader for every layer (alpha or additive by material) |
| `unity/Editor/StylizedFireBuilder.cs` | writes the materials and the prefab from code (headless-safe: `-executeMethod StylizedFireKit.EditorTools.StylizedFireBuilder.Build`) |
| `unity/Scripts/StylizedFire.cs` | the runtime control: `size` (m), `strength` 0–1, footprint, `Apply()` |
| `unity/Scripts/StylizedFirePool.cs` | pooled fires: `Spawn / Resize / SetStrength / Release` |
| `unity/Scripts/CampfireLight.cs` | the cozy key light: warm flickering shadow-casting point light |
| `unity/Scripts/CampfireCapture2x.cs` | offscreen 2× render → box downsample → ffmpeg MP4 + stills, batch-mode player |

Requires URP with the **Depth Texture** on (soft particles) and HDR on (the core and embers go above 1 for bloom).

---

## 1. The layer recipe

Eight particle systems under one root, all on the same shader, drawn in this order (sorting order in brackets):

| Layer | Blend | Look | Why |
| --- | --- | --- | --- |
| GroundGlow (−2) | additive | flat horizontal billboard, 3–3.6× width, orange, alpha ~0.55 | warm pool on the ground under the fire |
| Smoke (−1) | alpha | soft grey-violet puffs, alpha ~0.3, born near the tips, drifting downwind | depth and motion above the fire; *behind* the flames |
| **Red** (0) | alpha, **opaque inside the edge** | biggest, widest tongues; the outer silhouette | the dark rim band |
| **Orange** (1) | alpha, opaque inside the edge | slightly smaller, narrower | the body band |
| Yellow (2) | additive, low alpha | fewer, smaller, kept low and central, white-yellow → yellow → orange, fades out | the hot inner band |
| **Core** (3) | additive, no noise | soft white tongues low in the centre, alpha falls with size^0.8 | the hottest part is the *base*; the only thing that blooms hard |
| Embers (4) | additive | tiny dots born near the tips, slight negative gravity, wobble | life and scale |
| Glow (5) | additive | one big soft radial at ~⅓ height, alpha ~0.24 | local bloom without touching global bloom |
| FlickerLight (6) | Lights module | invisible carrier particles (alpha 0) each spawning a point light | cheap flicker for gameplay fires |

The key decisions:

- **Red and orange are alpha-blended and fully opaque inside the dissolve edge** (colour-over-life alpha = 1). Overlapping
  tongues then occlude each other as solid shapes: clean colour bands, never a muddy additive stack.
- **Tongues, not puffs.** The mask is a tongue shape (round base, widest at ~30 % height, pointed top), the particle size is
  3D (~1.7× taller than wide), the start rotation is only ±17° with a slow ±18°/s sway, so tips stay up.
- **Hot base, cool top.** Yellow and Core stay low; red owns the tips. If yellow reaches the top, the fire looks like a
  candle flame or a torch, not a campfire.
- **Smoke is soft and light**, born near the tips, drawn behind. Dark or hard smoke reads as "black cubes".

## 2. The shader (one HLSL file, Shader-Graph-style nodes)

Per pixel: `value = mask × noise`, then `alpha = step(dissolve, value)`, antialiased.

1. **Distortion.** A scrolling Simple Noise, remapped to −1..1 × `_DistortStrength`, offsets the UVs.
2. **Mask.** Either the default soft circle or the tongue shape (`_MaskShape` 0..1), raised to `_MaskPower`. Its outline
   is warped by the same distortion noise, more towards the tip (`_MaskDistort`), so every silhouette is a lick.
3. **Twirl.** The noise UVs are twirled around the centre (`_TwirlStrength`), with the twirl offset scrolling over time.
4. **Noise.** Simple Noise blended with Voronoi (`_VoronoiMix`, Voronoi angle animated), then `× _NoiseMul + _NoiseAdd`.
5. **Dissolve.** `Custom1.x` (a curve over the particle's life, e.g. 0.2 → 0.32 → 1) is the step threshold: the tongue
   erodes from the edges inwards as it rises. `Custom1.y` is a random −1..1 per particle added to every noise offset so
   no two particles share a pattern.
6. **Antialiased step.** `a = saturate((value − dissolve) / w)`, `w = max(_EdgeSoft, fwidth(value) × 1.5)`. One screen
   pixel of ramp keeps the hard edge from stair-stepping; `_EdgeSoft` 0.35–0.5 gives smoke and glows a soft edge.
   The ramp starts *at* the threshold, so a zero mask is always fully transparent.
7. **Soft particles** against the depth texture (`_SoftDistance`), so tongues don't cut into the ground or logs.
8. **Colour** = vertex colour × `_Tint` × `_Intensity` (2 for the bands). Additive layers fog towards black, alpha
   layers towards the fog colour.

Particle renderer: billboard, sort **youngest in front**, custom vertex streams `Position, Color, UV, Custom1.xy`
(→ `TEXCOORD0.xyzw`). Blend is a material property (`_SrcBlend/_DstBlend` = SrcAlpha/OneMinusSrcAlpha or SrcAlpha/One).

Starting values (the builder sets them all):

| Material | Mask | Noise | Edge | Intensity |
| --- | --- | --- | --- | --- |
| FlameAlpha (red, orange) | tongue, distort 0.3, power 0.8 | scale 7, Voronoi 0.5, twirl 4 | hard | 2 |
| FlameAdditive (yellow) | tongue | scale 6, Voronoi 0.35 | hard | 1.6 |
| Core | tongue, power 1.3, no noise | — | soft 0.5, dissolve bias −0.5 | 1.35 |
| Smoke | circle, power 1.3 | scale 5, Voronoi 0.55, twirl 3, amount 0.6 | soft 0.35 | 1 |
| Ember / Glow / GroundGlow | circle, power 2.5 / 1.4 / 1.8, no noise | — | soft 0.5 | 3.5 / 2 / 1 |

## 3. One control: size, strength, footprint

`StylizedFire.size` is the base width in metres; `Apply()` derives everything from it so one prefab covers a torch
(0.3 m) to an inferno (4 m+):

- height `H = size × heightRatio` (1.15 at 1 m, easing to 0.8× of that at 4 m — big fires are flatter);
- life `∝ size^0.35` (big fires look slower), tongue size `∝ size^0.75`, rate `∝ size^1.1`
  → **a big fire is more, smaller tongues**, not the campfire scaled up (that reads as a few giant blobs);
- tongues rise at `H / life`, are pulled towards a point above the fire (`orbitalOffsetY = 1.1 H`, radial −0.7) so
  the top tapers into tips;
- footprint: `Point` (circle ~0.65× width) under 1.5 m, `Circle` above, `Box` (+ `boxDepth`, turns with the
  transform) for pools, trenches and fronts.

`strength` 0..1 is "how much fire right now": it scales emission, rise (55–100 %), tongue size (45–100 %), glow and
light. `FadeTo(target, seconds)` eases it (re-applying at most 20×/s). Use it for grow-in, die-out and for driving the
fire from a simulation value (fuel, heat, flame height).

**Pool variant** (`StylizedFirePool`) for systems that own many fires: `Prewarm(n)` once, `Spawn(pos, size, growIn,
footprint, boxDepth, yaw)`, `Resize`, `SetStrength`, `Release(f, dieOut)` (fades out, then recycles), `ReleaseAll`.
Only the biggest fires (size × strength) keep the point light (`MaxLights` 8). When a simulation drives it:
group burning cells into bodies (connectivity, split big ones into ~4 m chunks, fit a box with PCA for the yaw), match
bodies to live fires nearest-first, glide positions (τ ≈ 0.3 s), resize only past ~8 % change and at most every 0.15 s
(resizing restarts shapes), and release a lost fire after ~0.25 s with a ~0.9 s die-out. Keep the simulation's tick
rate out of the visuals.

Cost (desktop): ~150 particles for a 1 m campfire, ~850 for a 4 m inferno; 20 pooled 2 m fires ≈ 7k particles,
+0.4–0.8 ms.

## 4. The cozy campfire

Coziness is light: a warm pool falling off into cool blue darkness. The fire itself stays as built.

- **Scale first.** Flames should stand ~1.5–2× the log pile. A 0.85 m fire on a 0.8 m log teepee (over a star of thick
  base logs) reads as a campfire; the same fire on a flat 0.35 m pile reads as a bonfire.
- **Key light = the fire.** One realtime point light, sRGB ~(1, 0.66, 0.38), intensity ~6, range ~11 m (far enough to
  put a warm side glow on the nearest trunks 4–5 m out: the fire lights the woods), just above the teepee apex
  (~1.05 m, inside the flames), **soft shadows on** so the logs and stones throw shadows across
  the ground. `CampfireLight` flickers it with three Perlin octaves (1.3, 4.7, 13 Hz) for about ±14 % — more reads as
  strobing — and wanders it a few cm so the shadows breathe. Give it its own shadow bias (≈0.6 depth, 0.8 normal):
  the default acnes on grazing log faces this close. URP ships with additional-light shadows off; turn them on in the
  scene's URP asset (or a copy that the scene switches to, so other scenes are untouched).
- **Warm fill.** A teepee hides the key from its own outer faces, so camera-facing bark goes black. Add a dim warm
  point light (~0.9, range ~3 m, no shadows) low on the camera side, flickering with the key, as ground bounce: bark
  reads dark brown with warm edges.
- **Moon.** A cool directional (~(0.6, 0.7, 1), ~0.45) low from the **back-side** of the camera line (not straight
  behind the fire, which lights only the faces you can't see): thin cool rims on trunk and stone edges against the
  warm pool. Lighter trunk albedo (~0.2) so the rim reads.
- **Ambient.** Trilight, dark blue sky (~0.075, 0.1, 0.17), darker equator, near-black ground. Shade must stay
  readable, not black.
- **Fog.** Exponential squared, dark blue (~0.045, 0.06, 0.1), density ~0.05: trunks 5–15 m out become layered
  silhouettes, pines at 15–25 m dissolve. Keep the background simple and dark: the fire is the hero.
- **Sky.** Procedural skybox, low exposure (~0.3), blue tint, the sun disc small as a moon.
- **Post.** Tonemapping **Neutral** (ACES pushes fire orange into red). Bloom threshold **above every lit surface**
  (~1.4) so only the core, embers and glows bloom; intensity ~0.45, scatter ~0.6, slightly warm tint. A milky haze
  means the threshold is too low — raise it, don't cut the intensity. Contrast +12, saturation +6, a gentle dark-blue
  vignette (~0.3).
- **Props.** Round-ish (10-sided) faceted logs with bark ridges and dark bark, charred toward the fire, glowing
  **only at the end caps and in the coals** (single glowing side faces read as flat yellow stickers; many in a grid
  read as a checkerboard), a deep red-orange ember emission under the bloom threshold, a stone ring, leaf litter, dark
  trunk silhouettes off the camera's sector. Keep cut wood ends dark too, or a firelit end blooms into a yellow coin.
  Nothing else in frame: the fire on its logs is the subject.

Shots that work (vertical FOV, fire at the origin, 0.85 m fire on a 0.8 m teepee): a slow push-in from ~5 m to ~3.4 m
at ~1 m height, tilted ~5° down, FOV 32 (the frame bottom must land on the lit ground inside the warm pool, or the
lower third is empty dark ground); a low orbit at ~2.9 m and 0.5 m height looking at 0.85 m, FOV 42; a close-up at
~2.4 m from 0.45 m height tilting up from the logs to the tongues, FOV 40 (leave flame tips and some sky clear of the
top, also in 4:5); a slow rise back out to near the push-in's first frame, so the clip loops. Join the shots with
~0.6 s dissolves. Render 4:5 natively (same vertical FOV) rather than cropping 16:9.

## 5. Recolouring and colour shifts

**Static recolour.** Recolour the bands, not the whole fire: each colour needs its own 3-tone ramp, with Red as the
deep outer tone, Orange as the mid tone, and Yellow plus Core as the hot tone (paler, near white). Keep the value steps of
the orange fire (dark rim, mid body, bright base), or it reads as a flat tint. Give the embers, glow, ground pool and lights
the mid-to-hot hue too. Example palettes in sRGB (outer / mid / hot / light):

| Colour | Outer | Mid | Hot | Light |
| --- | --- | --- | --- | --- |
| Green | (0.04, 0.5, 0.14) | (0.22, 0.9, 0.22) | (0.78, 1, 0.5) | (0.5, 1, 0.5) |
| Blue | (0.06, 0.16, 0.85) | (0.14, 0.5, 1) | (0.55, 0.88, 1) | (0.45, 0.65, 1) |

The easy way: make each layer's colour-over-life gradient greyscale (its brightness only, alpha kept) and set the hue with
the start colour. One gradient then serves every palette.

**Rising wave (new colour climbs from the base to the tips).** Fire particles are born at the base and rise as they age,
so the wave comes free: switch the *start colour* and leave the living particles alone. New births come up in the new
hue, the old ones carry the old hue to the tips and die, and the front climbs in about one particle lifetime (~1–1.5 s).
If a layer's colour lives in its gradient instead, run a copy of the layer with the new colour and swap emission (old off,
new on) at the switch. For a scripted or shader-driven front instead (e.g. a mesh fire), blend by height:

    h     = saturate((worldPos.y - fireBase) / fireHeight)   // 0 at the base, 1 at the tips
    front = (time - switchTime) / riseTime                   // 0 → 1 (go a little past 1 so the tips finish)
    k     = smoothstep(front - 0.12, front, h)               // 0 below the front, 1 above it; 0.12 = the soft band
    col   = lerp(newRamp(band), oldRamp(band), k)

**Light follows the flame.** Lerp the point light, any fill light and the flicker-light colour to the new palette's light
colour over the same rise time, with smoothstep easing. Embers, glow and the ground pool get the new start colour at the
switch, so their own short lives do the cross-fade. Leave the moon, sky and fog alone: the contrast with the steady
surroundings sells the change. Hold each colour ~1.5–2 s, and end on the original palette if the clip has to loop.

## 6. Capturing a clip

`CampfireCapture2x` (batch-mode player, no window, never steals focus): `Time.captureFramerate = 30`, each frame is a
URP `RenderPipeline.SubmitRenderRequest(cam, new StandardRequest { destination = rt2x })` (post included), then
`Graphics.Blit(rt2x, rt1x)` (bilinear at half-texel = 2×2 box filter), `ReadPixels`, and raw BMP frames piped into
ffmpeg (`-f image2pipe -c:v bmp -framerate 30 -i - -c:v libx264 -crf 12 -preset slow -pix_fmt yuv420p`). Pass
`-cfW 1080 -cfH 1350` to render a 4:5 version natively instead of cropping. Warm the fire up 3–4 s before recording.
For social upload, finish with `-crf 17 -profile:v high -pix_fmt yuv420p -color_range tv -colorspace bt709
-color_primaries bt709 -color_trc bt709 -movflags +faststart` (full-range yuvj420p shows washed out on some players).

## 7. Pitfalls (ten rounds of getting it wrong)

1. **Mesh ribbons with scrolling noise look "plasticky"** and flat; layering a darker back ribbon helps depth but
   translucent ribbons stacked read as **layered cellophane**.
2. **Opaque cut-out ribbons read as cut paper / glass shards**: tapering ribbons are stacks of trapezoids whose per-
   triangle UVs kink the contour; stretched discs draw long straight band edges.
3. **One tongue per cell = a field of candles.** A fire is one body with 2–3 peaks, not a picket fence.
4. **Camera-facing curtain cards with an eroded top** read as cardboard boxes (straight sides, flat tops, white slabs).
5. **Small upright particle bits** read as flat confetti; round puffs as popcorn; white cores as candle drops.
6. **Hard spikes, a row of separate base discs and dark smoke blocks** read as bubble wrap and black cubes.
7. **Full ±360° particle spin** throws tongue tips sideways and down: keep tips up (small lean, slow sway).
8. **Additive yellow at high alpha** stacks into flat white disks; keep it low, small and fading, and let a separate
   noise-free core make the base hot. Scale the core's alpha down with size, or big fires get a white blob.
9. **Translucent red/orange** goes muddy where tongues overlap; opaque-inside-the-edge bands stay clean.
10. **Bloom threshold below lit surfaces** turns the whole scene milky; tune bloom so only emitters exceed it, and
    give the fire its own glow particles instead of pushing global bloom. Also: the Lights module only runs while the
    system's renderer is enabled (keep the carrier's alpha 0 instead of disabling it), lights cast no shadows by
    default, and simulation tick rates (e.g. 10 Hz) must never step a fire's position or size.
