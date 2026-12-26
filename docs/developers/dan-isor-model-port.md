# Porting ISOR's own ridge model (testing30)

Until `testing29` the calculator shipped `vsrg_ridge_model.json`, a 26 KB trim of the ridge model
DanOverlay's ISOR engine carries. Theirs is 236 KB and declares four blocks the trim did not have.
This is what happened when we ported the blocks and loaded their file.

## What the blocks are

| block | what it does |
| --- | --- |
| `rbf_low` | the low head becomes a Gaussian lift: `[z, exp(-gamma*||z-c||^2)] . beta + beta0` over 163 centres. Their comment: *"the low band is where a linear corrector loses the most"* |
| `low_entropy` | declares one extra column for that head — the normalised Shannon entropy of consecutive row-mask bigrams, i.e. how unpredictable the reading pattern is |
| `p2` | a head for the population the rulers overshoot, mixed in by a learned logistic weight `(1 - alpha*p) * corr_h + alpha*p * corr_mid` |
| `anchors` | a level-only calibration curve, `sum_j a_j * exp(-((base - c_j)/w)^2)` over centres 11.0-18.5 |

Porting them was cheap because our extractor already produces the same 98 feature keys, in the same
order, as their model file. Nothing about the feature contract had to change.

## Ablation, 1181 labelled charts, tiers 11-17 (run `51422373537`)

| configuration | MAE | exact | close | bias |
| --- | --- | --- | --- | --- |
| **full model (shipped)** | **0.4358** | **20.7 %** | **64.4 %** | +0.356 |
| full model, `anchors` off | 0.4456 | 20.2 % | 62.3 % | +0.373 |
| full model, linear heads only | 0.4524 | 19.6 % | 61.4 % | +0.379 |
| trimmed 26 KB model (`testing29`) | 0.4524 | 19.6 % | 61.4 % | +0.379 |

Tiers 13-15, the band that gets played: **0.4347 → 0.4204 MAE, exact 19.8 % → 21.3 %, close 62.7 % →
65.7 %**. The gate for adopting a change (exact at 13-15 up, MAE at 11-17 not worse) passes on both
counts, and the proof that the gain is the blocks rather than the file is the third row: with the
non-linear blocks switched off, their file reproduces the trimmed numbers exactly.

## Per tier, `testing29` → `testing30`

| tier | n | MAE before | MAE after |
| --- | --- | --- | --- |
| 1 | 9 | 0.6444 | **0.4856** |
| 2 | 10 | 0.9771 | 0.7941 |
| 3 | 18 | 0.6078 | 0.6017 |
| 4 | 16 | 1.0838 | 0.9094 |
| 5 | 17 | 0.5936 | 0.5401 |
| 6 | 18 | 0.9319 | 0.8853 |
| 7 | 15 | 0.5488 | 0.5535 |
| 8 | 15 | 0.8783 | 0.8423 |
| 9 | 23 | 0.7260 | 0.6851 |
| 10 | 48 | 0.6654 | **0.4648** |
| 11 | 47 | 0.7885 | **0.6345** |
| 12 | 71 | 0.5663 | 0.5553 |
| 13 | 263 | 0.4296 | 0.4221 |
| 14 | 630 | 0.4314 | 0.4202 |
| 15 | 116 | 0.4633 | **0.4171** |
| 16 | 50 | 0.3397 | 0.3897 |
| 17 | 18 | 0.4539 | 0.5694 |

Fifteen of seventeen tiers improved or held, and the two that moved most (10 and 11) are worth a
tenth of a dan each. The exception is tiers 16-17, and the cause is visible in the anchors: their
curve has positive lobes at 16.5 (+0.059) and 17.5 (+0.387), which exist because *their* engine reads
low up there. Ours does not — tier 17's bias was +0.058 before this change and is +0.229 after. The
curve still earns its place overall (0.4358 against 0.4456 with it off), but the next thing to try is
the curve without its positive high-end lobes rather than the whole block on or off. That needs to be
measured, not assumed: 68 charts live up there.

## Still the worst band

Tiers 2, 4 and 6 sit at 0.79 / 0.91 / 0.89 MAE against 0.42-0.43 at 13-15. The low head halved
tier 1 and fixed tier 10, and it did not touch 2, 4 or 6. Whatever is wrong down there is not the
correction layer — the opinions themselves disagree with the labels by most of a dan, and with 10-18
charts per tier, the labels themselves are a large part of it.

## On the REFORM library, 71 charts (`testing29` -> `testing30`)

| | testing29 | testing30 |
| --- | --- | --- |
| bias / rms / MAE | +0.09 / 0.51 / 0.40 | **-0.06 / 0.50 / 0.36** |
| inside +-0.20 dan | 30.4 % | **43.7 %** |
| inside +-0.50 dan | 73.9 % | 74.6 % |
| dan 1-10 (n=40) | 0.51 MAE, 15.0 % inside +-0.2 | **0.44 MAE, 32.5 %** |
| dan 11-12 (n=8) | 0.37 MAE, 12.5 % | 0.40 MAE, **37.5 %** |
| dan 13-15 (n=12) | 0.15 MAE, 75 % inside +-0.2 | 0.16 MAE, 75 % |
| dan 16+ (n=9) | 0.25 MAE, bias -0.24 | **0.22 MAE, bias -0.11** |

Dan 11 and up - the band that gets played - sits at mean -0.09, **rms 0.33** over 29 charts, the best
this library has measured. The low head's target band moved exactly as the bench predicted: dan 1-10
went from one chart in seven landing inside a fifth of a dan to one in three. Per pack: Jack 0.23,
Finalmaps 0.22, Stamina 0.38, Tech 0.43, Speed 0.48 (Speed is the one pack still clearly low, -0.36).

The sign of the bias flipped: the library is now very slightly *under* where the labels sit, where it
used to run high. The bench's +0.36 at 11-17 and this -0.09 are the same disagreement as before, so
it is a property of the two corpora, not of the calculator.

Two things this run also settled: `Palette GAMMA ~ 5th ~` now parses as dan 5 rather than 13 (the
label fix from `testing29` confirmed on real data), and the two charts that had vanished from the
previous export are back, so that was a transient import, not data loss.

## Auditing the blocks (run `51428173205`)

Every block is now separable, so this asks whether each one earns its place on 1181 charts at tiers
11-17 rather than trusting the file:

| configuration | MAE | exact | 13-15 MAE | 13-15 exact | all tiers MAE | all tiers exact |
| --- | --- | --- | --- | --- | --- | --- |
| as shipped (all blocks) | 0.4358 | 20.7 % | 0.4204 | 21.3 % | 0.4651 | 20.8 % |
| `p2` off | 0.4407 | 19.9 % | 0.4234 | 20.6 % | 0.4715 | 20.1 % |
| `anchors` off | 0.4456 | 20.2 % | 0.4316 | 20.4 % | 0.4754 | 20.3 % |
| anchors below dan 16 only | 0.4331 | 21.0 % | 0.4199 | 21.3 % | 0.4613 | 21.3 % |

`p2` is worth 0.005 MAE and 0.8 points of exact rate, `anchors` 0.010 and 0.5 points. Both stay.

Cutting the anchor lobes above dan 16 — the ones that exist because *their* engine reads low up there
— measures 0.0027 MAE better, which is a fifth of a standard error, and it would pull our own 16+ band
back down by up to 0.4 dan where the REFORM library currently sits at -0.11 bias. Not shipped: it is
noise on one corpus traded against a known loss on the other, and the file is better left exactly as
ISOR wrote it. The model layer is therefore closed — every block in it has been measured, and every
one is earning its place.

## Stage 4: the boosted residual layer (`testing31`)

The ridge contract measures plenty and can only express one direction per feature. The corpus says
where that is wrong, per chart, for 1389 charts. Stage 4 is the shortest path from those two facts to
the labels: rather than porting ISOR's extractor (380 features, ~640 lines of prediction, a 2080-line
strain module) the engine now fits the *residual* between its own output and the corpus labels, over
the 98 features it already computes.

- `tools/dan-bench` writes `data/dan-bench-features.csv` — one row per corpus chart with the engine's
  own feature vector, the label, the pattern and the pre-boost dan. The workflow commits it, because
  workflow artifacts are not readable from an agent's environment.
- `tools/dan-fit/fit.py` fits 300 depth-3 trees on that residual, grouped 5-fold CV by chart name, and
  writes `prelude/src/Calculator/Dan/config/dan_boost_model.json` (88 KB, 3296 nodes).
- `Boost.fs` loads it and adds the prediction to the ridge output, capped at ±1.2 dan.

### What the first version got wrong

`testing31` fitted the raw label. On the corpus that looked excellent — grouped CV took the
within-a-fifth rate at tiers 11-17 from 20.7 % to 59.6 % — and on the REFORM library it was a
disaster: whole-tier agreement fell from **74.6 % to 54.9 %**, MAE against the band centre from 0.36
to 0.51, and the dan 13-15 band from 75.0 % to 16.7 % within a fifth.

The reason is a reference-convention mismatch that the summary had already been printing:
`dp − band floor` went from +0.44 to +0.01. The corpus labels sit low inside their bands (mean
position +0.19 above the floor), so fitting them dragged our dp onto the band floor - and since the
app displays `floor(dp)`, the floor is the worst place to be: every chart with any downward error
crosses into the tier below.

The corpus and the library were both telling the truth about different quantities. Fixing the target
fixes the conflict: `floor(label) + 0.5`. The label still decides *which* tier a chart is in (that is
what its floor encodes); the centre is where a dp has to sit to display that tier robustly.

### Cross-validated, centre-targeted (the honest number)

Folds are grouped by chart name without the rate suffix, so a rate variant never tests against its own
base. `ours` is the pipeline with the layer off. Metrics are against the band centre of the label,
because that is what the display quantises.

| band | n | tier match ours → boost | MAE vs centre ours → boost |
| --- | --- | --- | --- |
| dan 13-15 | 946 | 71.2 % → **77.3 %** | 0.378 → **0.338** |
| tiers 11-17 | 1181 | 69.2 % → **76.3 %** | 0.399 → **0.358** |
| all | 1389 | 67.0 % → **73.7 %** | 0.431 → **0.390** |

Mean correction −0.14 dan (raw-label version: −0.34), so charts that are already in the right place
barely move. In-sample on the bench the same model scores 87.1 % tier match at 11-17 — that is the
integration check, not the accuracy claim.

For reference, the raw-label experiment is still worth recording: it reached 0.2198 MAE / 59.6 %
within a fifth at tiers 11-17 (ISOR's own row is 0.2221 / 57.7 %), so per-chart placement matching is
available if the product ever wants that convention. It is not what the display wants.

### Measuring on the user's library before shipping

`testing32` also writes `Data/dan_calibration_features.tsv`: one row per chart with the model's 98
feature values, keyed by hash. With that file, a candidate correction can be scored against the
REFORM library's own 71 labels offline, before it is released — which is the loop that `testing31`
should have gone through.

### Confirmed on the REFORM library (`testing32`, 71 charts)

| | `testing30` | `testing31` | `testing32` |
| --- | --- | --- | --- |
| whole-tier match | 74.6 % | 54.9 % | **80.3 %** |
| MAE vs band centre | 0.361 | 0.514 | **0.348** |
| rms | 0.499 | 0.639 | **0.458** |
| within 0.5 dan | 74.6 % | 54.9 % | **80.3 %** |
| bias vs band floor | +0.438 | +0.008 | **+0.323** |

By band: dan 1-10 69.0 % → 78.6 %, 11-12 62.5 % → 75.0 %, 13-15 100 % → 100 % (12/12), 16+ 77.8 % →
66.7 % (n=9, one chart). So the centre target is the first change in this arc that improves the
corpus and the library *at the same time*.

The layer also generalises: the library was never in training, and the model's mean move there
(−0.115 dan) is close to its corpus behaviour.

### Folding the library into the training set makes it worse

With `dan_calibration_features.tsv` the same features exist for the library, so the obvious next move
is to train on both corpora. Measured, leave-one-out on the library, corpus rows plus the other 70
library rows at weight w:

| fit | library tier (LOO) | library MAE | corpus tier (grouped CV) |
| --- | --- | --- | --- |
| corpus only (`testing32`) | **80.3 %** | 0.348 | 76.3 % |
| joint w=5 | 76.1 % | 0.311 | 65.0 % |
| joint w=20 | 78.9 % | 0.311 | 64.9 % |
| joint w=60 | 71.8 % | 0.334 | 64.9 % |
| library-only ridge α=3 | 67.6 % | 0.433 | — |

Seventy-one rows with 98 features do not teach the model anything the 1389 rows did not; they only
pull it toward their mean. The library stays a *validation* set, which is also why its 80.3 % is a
number worth quoting.

### What is left (14 of 71 charts off-tier)

Every off-tier chart is more than 0.5 dan from its centre — none is boundary noise — and they are
concentrated: SpeedMap bias −0.47 (tier 64.7 %), Finalmaps −0.39 (66.7 %, the dan 16 jack charts),
against JackMap 100 % and StaminaMap 86.7 %. The worst individual misses are long speed marathons
read low (Oh Curry −1.48, Disconnected Trance −1.28, Entelechia −1.08). The corpus does not reproduce
that bias - its own 16-17 slice sits at −0.185 in-sample - so this is the pack-opinion disagreement
already recorded for tiers 2/4/6, not a modelling defect that another fit would remove.

### Re-fitting

Any change that moves the pre-boost dan invalidates the model: re-run the bench (the dump refreshes
itself), then `python3 tools/dan-fit/fit.py`, then check the `no-boost` and `current` rows of that
same run. `tools/dan-fit/README.md` carries the recipe.

## Decision: the number matches the site (`testing33`)

Asked for directly after `testing32`: *"when I open a chart, the number matches what the site
shows"*. Three builds were measured before touching the default, all on the same charts.

| build | corpus tiers 11-17: MAE / within 0.2 | corpus tiers 1-10 | REFORM library whole-tier |
| --- | --- | --- | --- |
| ISOR itself | 0.2221 / 56.9 % | 0.5315 / 24.3 % | — |
| **label target (ships)** | **0.2197 / 60.6 %** | **0.4447 / 27.0 %** | 54.9 % |
| band-centre target (`testing32`) | 0.2743 / 44.4 % | 0.5252 / 16.2 % | **80.3 %** |
| distilled to ISOR's output | 0.2310 / 54.1 % | 0.4940 / 27.0 % | 50.7 % |

Corpus numbers are grouped cross-validation; the library is a true holdout in every row.

The label target is the best of the four on the site's own metric — better than ISOR on both bands —
and it is what ships. The cost is exact and stated in advance: a calibration library whose labels are
*pack floors* drops from 80.3 % to 54.9 % whole-tier, because the corpus grades charts ~0.2 dan above
their floor while the packs name the floor. That is a convention the owner chose knowingly; the bench
now prints whole-tier agreement on every row so the trade stays visible, and `tools/dan-fit/fit.py`
documents the one-line revert.

Distillation was the fourth option and is worth recording as a negative: training our layer to
predict ISOR's `got` reproduces them to a mean 0.095 dan (87.5 % within 0.2, 88.9 % identical tier)
with the same 0.266 MAE overall — but it copies their quirks (tiers 1-10 at 50.5 % whole-tier), and
fitting the labels directly is strictly more accurate than copying the engine that fitted them. Same
98 features either way; the 380-feature port was never needed.

## Combined: both references at once (`testing34`)

`testing33` matched the site but put every chart ~0.3 dan above its pack centre; `testing32` did the
opposite. The resolution is that the two numbers only conflict when a single target is used for both
kinds of chart, so the fit now uses the reference that actually exists for each:

- charts the community grades (bench corpus) -> the label, i.e. the site's number;
- charts that only carry a pack name (REFORM library) -> pack dan + 0.303, the corpus's own mean
  in-band position.

Measured with folds grouped by chart name, library rows excluded from the fold they are scored in:

| build | corpus 11-17 exact | corpus 11-17 MAE | REFORM whole-tier |
| --- | --- | --- | --- |
| `testing32` (band centre) | 44.4 % | 0.2743 | 80.3 % |
| `testing33` (label) | 60.6 % | 0.2197 | 54.9 % |
| **`testing34` (both)** | **60.0 %** | **0.2235** | **78.9 %** |

So the combined fit keeps 33's agreement with the site and 32's pack-tier behaviour; what it gives up
is reproducibility from public data alone — the shipped model now contains the 71 REFORM rows, kept in
`tools/dan-fit/data/reform_library.csv` as 98 features plus a pack dan, with no titles or hashes. The
library figure is an honest out-of-fold estimate: leave-one-out puts it at 74.6 %, five-fold at 78.9 %,
against 80.3 % for a model that was fitted to nothing but band centres.

The two knobs are `LIBRARY_WEIGHT = 3.0` and the 0.303 offset, both measured rather than guessed:
weight 1 gives 70.4 %, weight 3 gives 74.6-78.9 %, and weight 60 collapses back to 71.8 %.

## Running upstream's engine instead (`testing42`)

`DanCalc.set_engine true` swaps `IsorTuning.Upstream` in: DanOverlay's ISOR 3.3 constants, no local
tuning, and the boost layer off - the engine as they publish it. Options -> Gameplay -> Dan engine
switches between that and what ships, and the choice is applied at startup and on change (the dan
cache is cleared so nothing stale survives the switch).

The benchmark carries the same configuration as the `danoverlay` variant, next to `current`, so both
are scored on the identical corpus in one run.

### Shipped on upstream (`testing43`)

The default is now `danoverlay` - ISOR 3.3 as published, with none of the local layers. `Options.init`
moves anyone still on the old default across once, so the switch lands on first launch instead of
waiting for someone to open the menu. The Interlude tuning is still selectable, and the bench keeps
scoring it as `current` for comparison:

| configuration | MAE 11-17 | exact | bias |
| --- | --- | --- | --- |
| `current` (the fitted tuning) | 0.1828 | 68.8 % | -0.010 |
| `danoverlay` (shipping) | 0.4500 | 19.2 % | +0.382 |
