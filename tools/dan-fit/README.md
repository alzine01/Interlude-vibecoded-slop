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
