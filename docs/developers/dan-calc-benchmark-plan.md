# Dan calculator — benchmark plan

Status: stage 0 done (baseline), stage 1 done (all three local divergences validated).

## Why

The dan calculator in `prelude/src/Calculator/Dan/` is a port of the ISOR engine from
[DanOverlay](https://github.com/acarranzao1a-png/Dan-Overlay) (MIT), roughly its 3.0–3.1 era.
Upstream is now 3.3 and reports **MAE 0.1722, 71.89 % of 1103 maps within ±0.20 dan** on the
[Leo_Black VSRG benchmark](https://github.com/LeoBlackMT/VSRG-DanEstimation-Benchmark), tiers 11–17.

Our current evidence for the engine is 60 REFORM marathon charts from one library: mean deviation
+0.06 dan, rms 0.23 dan in tiers 13–15, no trend with dan. That is good, but it cannot separate
"our engine is right" from "our engine and REFORM's labeller agree".

The benchmark repo provides the missing thing: **1450 `.osu` charts** and **1397 labelled rows**
(1200 in tiers 11–17, 1011 in 13–15), plus per-algorithm prediction CSVs in the same
`name, expected, got, delta` format as the comparison site.

## What we know differs from upstream

Every one of these was a deliberate local change, justified on the 60-chart sample. Each is a
candidate for the benchmark to overrule.

| item | ours | upstream 3.3 |
| --- | --- | --- |
| strain SR vote | base 0.40, cap **0.50** | base 0.50, cap **0.80** |
| MSD vote | base 0.25, cap **0.45** | base 0.20, cap **0.35** |
| choke vote | remainder, floor 0.05 | base 0.30, floor 0.05 |
| ruler routing | switch, jack density as tie-break only | continuous 3-way mixture, jack density is a full-weight rescue (`k=40`, `x0=0.15`) |
| alpha/beta window | 9.3 → 13.3, k=6 | 9.8 → 12.8, k=8 |
| learned ridge layer | `APPLY_LEARNED_LAYERS = false` | on, 236 KB model |
| tables (`sr_means`, choke, MSD) | hand-tuned, older | re-tuned (jack ε 9.13 vs our 8.76) |
| rice model | absent | 2.4 MB trees/kernels |

## Results so far

### Stage 0 - baseline (our engine as shipped in `testing27`)

1389 of 1397 labelled charts analysed (99.4 % coverage, 8 charts fail to convert).

| region | n | MAE | RMSE | exact (<=0.20) | close | bias |
| --- | --- | --- | --- | --- | --- | --- |
| all | 1389 | 0.5548 | 0.6844 | 17.8 % | 51.5 % | +0.388 |
| tiers 11-17 | 1181 | 0.5142 | 0.6072 | 17.7 % | 53.5 % | +0.409 |
| tiers 13-15 | 1009 | 0.4848 | 0.5630 | 18.1 % | 56.3 % | +0.417 |

Upstream ISOR 3.3 reports 0.1722 MAE / 71.89 % exact on tiers 11-17. We are ~3x worse in MAE and
~4x worse in exact rate, with a systematic **+0.4 dan bias** that grows with tier (+0.20 at tier 11,
+0.38 at 13, +0.55 at 15, +0.57 at 17). The same engine reads +0.06 against REFORM's labels, so the
two label sets disagree by roughly 0.35 dan on this population - which is exactly the Mario Paint
discrepancy (+0.29) seen on the comparison site.

Worst areas: LN charts (MAE 0.82, bias -0.15, four of the five largest misses), the `course` pattern
(bias +0.90), and tiers 15-17 where exact rate falls to 5-8 %.

### Stage 1 - our three local divergences (1181 charts, tiers 11-17)

| configuration | MAE | exact | bias |
| --- | --- | --- | --- |
| alpha/beta window 9.8-12.8 k=8 (upstream) | 0.5098 | 18.1 % | +0.404 |
| **as shipped** | **0.5142** | **17.7 %** | **+0.409** |
| SR/MSD weights as upstream (0.50/0.80, 0.20/0.35) | 0.5246 | 16.7 % | +0.428 |
| jack density as a full rescue (upstream) | 0.5373 | 15.8 % | +0.440 |
| all three upstream | 0.5476 | 14.2 % | +0.460 |

Conclusions:

- **Removing the jack density rescue was right.** Restoring upstream's behaviour is the worst single
  change, and it gets worse when combined. `testing24` is confirmed on 1181 charts.
- **Our weight caps beat upstream's** in our engine (0.5142 vs 0.5246). Their caps are co-tuned with
  the rice model and the learned corrector that we do not have; transplanting them alone hurts. This
  is the "partial sync is a trap" warning, now measured.
- The alpha/beta window difference is 0.004 MAE and 0.4 points of exact rate, against a standard
  error of ~0.018 MAE at n=1181. Not significant; keeping ours.
- Therefore **tuning is not where the 3x gap lives**. It has to be the structural pieces we lack:
  the learned ridge corrector, the rice model, and the per-skillset mixing arithmetic.

### Stage 3a - the learned layer we already ship (1181 charts, tiers 11-17)

| configuration | MAE | exact | close | bias |
| --- | --- | --- | --- | --- |
| **ridge layer on** | **0.4535** | **19.4 %** | **61.5 %** | +0.388 |
| ridge on + upstream alpha/beta window | 0.4536 | 19.3 % | 61.5 % | +0.388 |
| ridge off, upstream window | 0.5098 | 18.1 % | 53.9 % | +0.404 |
| ridge off, as shipped before | 0.5142 | 17.7 % | 53.5 % | +0.409 |

Turning the layer on is worth **0.061 MAE, +1.7 points of exact rate and +8 points of charts within
0.50** - about 3.4 standard errors, on 1181 charts. Nothing in the plan so far has moved the number
this much. `testing14` had switched the layer off because it was adding +0.53 dan on top of a blend
that was itself wrong; with the blend where it is now, the correction helps.

The alpha/beta window makes no difference once the layer is on (0.4535 vs 0.4536), so ours stays.

**Adopted:** `IsorTuning.Current.ApplyLearned = true` from `testing28` onwards. The debug line no
longer claims the ridge opinion is unused.

## Stages

Each stage ends with a number, and a change is adopted only if it improves **exact rate at tiers
13–15 without worsening MAE at tiers 11–17**. The losing side stays behind a flag rather than being
deleted — upstream documents its own reverted optimisation the same way.

### Stage 0 — bench harness (deliverable: our score)

- `tools/dan-bench/`: console app, reads `samples/data.csv`, parses each `.osu` with
  `Beatmap.TryReadFromFile` + `OsuConverter.convert` (both already in `prelude`), calls
  `DanCalc.analyze`, and prints MAE / RMSE / exact (≤0.20) / close (≤0.50) / coverage, overall and
  per tier, plus a per-map CSV of ours-vs-expected.
- CI job `dan-bench` on `windows-x64-release.yml`: downloads `samples.7z` from the benchmark repo at
  run time (not committed), extracts, runs, uploads the results as an artifact and prints the
  summary table.
- Gate: none. This stage only establishes the baseline number.

### Stage 1 — A/B our three local constants (deliverable: three yes/no answers)

Run the harness with each divergence reverted to upstream, one at a time:

1. jack density as a full-weight rescue instead of a tie-break,
2. SR/MSD weight caps 0.50/0.45 → 0.80/0.35,
3. alpha/beta window 9.3–13.3 k=6 → 9.8–12.8 k=8.

Cheap: they are already named constants. Whichever set wins the gate becomes the default; the other
stays behind a flag. This stage may well overturn `testing24` — it was decided on one map.

### Stage 2 — calibration data sync (deliverable: table update, or a documented "no")

Replace the hardcoded `SKILLSET_SR_MEANS`, `SKILLSET_CHOKE_MEANS` and `MSD_MEANS` with the values in
upstream's `config/sr_means.json` and whatever populates the other two, then re-measure. This is the
one stage where a partial sync is acceptable, because tables are the most isolated layer.

### Stage 3 — learned ridge layer (deliverable: on/off decision with a number)

Port the four model blocks we lack (`rbf_low`, `p2`, `anchors`, `low_entropy`) and the newer
`lin_base`/`lin_blend`, load the 236 KB `vsrg_ridge_model.json`, and turn `APPLY_LEARNED_LAYERS` on.
Depends on the 98 features in the model matching upstream's `feature_extractor.py` exactly — the
Python extractor can be run over the same 1450 charts as an oracle, so feature parity is checkable
chart by chart rather than by eye.

### Stage 4 — rice model (deliverable: the last ~0.03 MAE, if it is worth weeks)

2.4 MB of gradient-boosted trees and kernel blocks, fed by the 17-vector biomechanical strain
features. Loadable as data; the work is `StrainBio.fs` reproducing `strain.py` (2080 lines) exactly.
Only attempted if stages 1–3 leave a gap worth the effort.

## Risks

- **Feature parity is the whole risk.** A model ported onto features that differ in the third
  decimal produces confident nonsense, and no error is raised. Anything that feeds a learned model
  must be diffed against the Python extractor over the full corpus before it is trusted.
- **Two label sets.** The benchmark's labels (Leo_Black) are not REFORM's. If a change improves
  benchmark MAE but moves us away from REFORM's labels, that is a decision for the user, not for the
  harness — both numbers get reported.
- **CI cost.** 1450 charts per run; the calculator spends most of its time in the MinaCalc bridge
  and Sunny SR. Runs are parallelised and reported as an artifact, not a pass/fail gate.

## Not doing

- Rewriting the engine from scratch. Upstream is the same engine, ahead of us; the work is sync and
  measurement, not reimplementation.
- Fitting anything to a single chart. `Mario Paint` reads 15.77 against a site value of 15.48; that
  difference is what the corpus is for.
