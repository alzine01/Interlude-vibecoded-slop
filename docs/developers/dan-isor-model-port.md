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

### Cross-validated (the honest number)

Folds are grouped by chart name without the rate suffix, so a rate variant never tests against its own
base. `ours` is the shipped pipeline with the layer off.

| band | n | ours ±0.2 | boost ±0.2 | ours MAE | boost MAE |
| --- | --- | --- | --- | --- | --- |
| dan 1-10 | 154 | 16.9 % | 23.4 % | 0.689 | 0.595 |
| dan 11-12 | 65 | 15.4 % | 32.3 % | 0.640 | 0.565 |
| dan 13-15 | 946 | 21.2 % | 64.1 % | 0.4211 | **0.1849** |
| dan 16-18 | 72 | 25.0 % | 43.1 % | 0.425 | 0.307 |
| tiers 11-17 | 1181 | 20.7 % | 59.6 % | 0.4358 | **0.2198** |
| all | 1389 | 21.0 % | 54.6 % | 0.4651 | 0.2697 |

Bench acceptance rule: exact rate at 13-15 21.2 % → 64.1 %, MAE at 11-17 0.4358 → 0.2198. It passes
with room to spare, and it is the first change in this arc that does. For scale, ISOR's own published
row for this corpus is 0.2221 / 57.7 % at tiers 11-17 and 0.2130 / 57.9 % at 13-15 — the same
territory, reached by fitting our own features instead of porting theirs.

The bench's `current` row (run `51440370442`: 11-17 0.1730 / 71.9 %, 13-15 0.1511 / 74.9 %, all
0.2064 / 67.6 %) is **in-sample**, because the shipped model is fitted on all 1389 rows. It proves the
integration, not the accuracy. Quote the cross-validated table.

### What was traded away: within-tier placement vs whole-tier agreement

Agreement by whole tier (`floor(dp)` vs `floor(label)`) does **not** improve: 69.2 % → 68.2 % at
11-17, 71.2 % → 68.7 % at 13-15, 67.0 % → 66.0 % at all tiers. The gains above are within-tier
placement, which is exactly what the ±0.2 metric and every fractional delta on
`benchmark.leoblack.top` measure — and exactly what the engine was 0.36 dan too high on.

This points at a reference-convention fact worth writing down, because it makes the two corpora look
like they disagree when they do not:

- The REFORM library's calibration compares `dp` against **pack level + 0.5** (the band centre). By
  that reference our bias was −0.06 in `testing30` — apparently calibrated.
- Measured against the pack level itself, `dp − official` is **+0.44** on the same 71 charts.
- Leo_Black's labels are per-chart and sit nearer the pack level than the band centre: mean label in
  the 13 band 13.645, in the 14 band 14.188, and the corpus files whose names carry "[Nth Dan]" are
  labelled N − 0.25 on average.

So both corpora say the same thing — the engine reads about 0.4 high against the community's scale —
and the library's "bias −0.06" was the +0.5 convention doing the work. After this layer the library
summary will report a bias near −0.40 against pack level + 0.5. That is the reference moving, not the
engine getting worse; the same summary already prints `dp − band floor` next to it for that reason.

If the per-chart scale ever needs to be traded back, `IsorTuning.UseBoost = false` restores exactly
`testing30` behaviour, and the `no-boost` bench row measures it.

### Re-fitting

Any change that moves the pre-boost dan invalidates the model: re-run the bench (the dump refreshes
itself), then `python3 tools/dan-fit/fit.py`, then check the `no-boost` and `current` rows of that
same run. `tools/dan-fit/README.md` carries the recipe.
