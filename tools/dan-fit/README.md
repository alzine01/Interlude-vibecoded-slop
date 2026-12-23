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

Bench corpus, 1389 labelled charts. The target is the *centre* of each label's band
(`floor(label) + 0.5`), because the app displays `floor(dp)`: sitting at the centre is what keeps a
chart in its tier, and fitting the raw label instead lands dp on the band boundary (that mistake cost
20 points of whole-tier agreement on the REFORM library in `testing31`).

`ours` is the shipped pipeline with the layer off.

| band | n | tier match ours → boost | MAE vs centre ours → boost |
|---|---|---|---|
| dan 13-15 | 946 | 71.2 % → **77.3 %** | 0.378 → **0.338** |
| tiers 11-17 | 1181 | 69.2 % → **76.3 %** | 0.399 → **0.358** |
| all | 1389 | 67.0 % → **73.7 %** | 0.431 → **0.390** |

Mean correction −0.14 dan. The bench row labelled `current` is *in-sample* (the shipped model is
fitted on all 1389 rows) and therefore optimistic; `no-boost` is the honest pre-layer row. The table
above is the estimate to quote.

## Re-fitting

Any change to the pipeline that moves `got` invalidates the dump: re-run the bench, then this
script, then check the `no-boost`/`current` rows in the same run.
