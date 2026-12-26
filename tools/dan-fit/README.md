# Fitting the dan boost layer

The ridge contract (`Ridge.feature_vector`) measures plenty and expresses one direction per
feature. The dan-bench corpus says where that is wrong, per chart. `Boost` is the cheapest way to
use it: a 300-tree, depth-3 gradient-boosted model over the *same* 98 features, predicting the
residual between the shipped pipeline and the community label.

```sh
# 1. run the bench (CI does this and commits the dump)
dotnet run -c Release --project tools/dan-bench/DanBench.fsproj -- \
    bench-corpus/charts bench-corpus/data.csv msd.exe dan-bench-results.csv

# 2. fit; writes prelude/src/Calculator/Dan/config/dan_boost_model.json
python3 tools/dan-fit/fit.py
```

`pip install scikit-learn` is the only dependency.

## Cross-validated result (GroupKFold by chart name, 5 folds)

Two targets, one per kind of chart - see the comment block in `fit.py`:

* bench corpus rows -> the corpus label, the number the site prints;
* `data/reform_library.csv` rows -> pack dan + 0.303, the corpus's own in-band position, weight 3.

| build | corpus 11-17 exact | corpus 11-17 MAE | REFORM whole-tier |
|---|---|---|---|
| band-centre target (`testing32`) | 44.4 % | 0.2743 | 80.3 % |
| label target (`testing33`) | 60.6 % | 0.2197 | 54.9 % |
| **both (ships, `testing34`)** | **60.0 %** | **0.2235** | **78.9 %** |

The bench's `current` row is in-sample and optimistic; `no-boost` is the honest pre-layer row.

## Re-fitting

Any change to the pipeline that moves `got` invalidates the dump: re-run the bench, then this
script, then check the `no-boost`/`current` rows in the same run.

### v527 refit (`testing44`)

Until `testing44` the dump came from the bench's own `msd.exe`, an older MinaCalc, while the app
takes MSD from the v527 bridge - so the layer was fitted on features the game never produces, and the
library rows (exported by the app) never matched the corpus rows. The bench now scores with
`msd527.exe` and the layer is refitted on that dump: grouped CV gives tiers 13-15 **0.192 MAE /
63.1 % within 0.20** (was 21.6 % before the boost), tiers 1-10 0.617/21.4 %, 16-18 0.334/38.9 %.
The same refit puts the corpus and the REFORM library on one feature scale for the first time.

### The owner's own labels (`testing45`)

`data/user_library.csv` holds the 85 labelled 4K rice charts exported from the app, 21 of them over
four minutes - the only long-chart labels that exist, since neither the corpus (16 rows in 400-500 s)
nor the REFORM library (nothing over four minutes) covers them. They are fitted at library weight
against the same `official + 0.303` convention, with `base_dp` reconstructed as `dp - boost` from the
old model's correction on the same features.

Measured on those 85 charts, before and after adding them:

| | whole-tier | bias vs convention | abs error | past 4 min |
| --- | --- | --- | --- | --- |
| before | 36.5 % | -0.39 | 0.41 | -0.55 |
| after | 87.1 % | -0.18 | 0.20 | -0.13 |

The corpus grouped CV is unchanged by the addition (tiers 13-15: 0.192 MAE / 63.1 %), which is the
gate that says the extra rows bought the library without costing the corpus.
