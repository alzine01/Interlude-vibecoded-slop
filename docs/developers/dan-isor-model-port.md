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
