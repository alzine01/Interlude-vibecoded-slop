"""Fit the dan boost model from the bench feature dump.

    dan-bench (in .github/workflows/dan-bench.yml) writes data/dan-bench-features.csv: one row per
    corpus chart with the engine's own ridge feature vector (`f0..f97`), the label, the pattern and
    the dan the engine produced. This script fits the residual between the engine and the labels.

    python3 tools/dan-fit/fit.py

It needs scikit-learn and numpy. Two things it must keep doing:

  * the fold grouping in the cross-validation is by chart name without the rate suffix, so a 1.3x
    variant is never in the test fold while its base chart is in the training fold. Ungrouped folds
    overstate the result by about 0.01 MAE.
  * `got` in the dump is the pre-boost dan, and the shipped model predicts `centre - got`. If the
    dump ever starts carrying post-boost dp, the residual becomes self-referential and the model
    will look better than it is.
"""

import csv,re,json,numpy as np
from sklearn.model_selection import GroupKFold
from sklearn.ensemble import GradientBoostingRegressor as GBR
rows=list(csv.DictReader(open('data/dan-bench-features.csv',newline='',encoding='utf-8-sig')))

fcols=[c for c in rows[0] if c.startswith('f')]
X=np.array([[float(r[c]) for c in fcols] for r in rows])
y=np.array([float(r['expected']) for r in rows]); got=np.array([float(r['got']) for r in rows])
groups=np.array([re.sub(r'[\s_\-]*\[?\d\.\d+x?\]?','',r['name']).lower().strip() for r in rows])
P=dict(max_depth=3,n_estimators=300,learning_rate=0.04,min_samples_leaf=20,subsample=0.8,random_state=7)

# The target is the combination the engine's owner asked for: both builds' best aspect.
#
#   graded charts (the bench corpus)  -> the corpus label itself, the number the site prints
#   pack-labelled charts (REFORM)     -> the band position the labels imply, pack dan + 0.303
#
# Why two targets: a single number cannot be both at the band centre and on the label, because the
# corpus grades charts ~0.3 dan above their band floor. Picking either alone costs something the
# owner wants - the label target was `testing33` (site parity, 54.9% whole-tier on the REFORM
# library) and the centre target was `testing32` (80.3% whole-tier, but 0.2743 MAE against the
# labels and every chart ~0.17 dan away from the site's number). Training each kind of chart against
# the reference that actually exists for it gets both, measured: corpus tiers 11-17 exact 60.0% /
# MAE 0.2235 (label target 60.6% / 0.2197, centre 44.4% / 0.2743) and REFORM whole-tier 78.9%
# (label 54.9%, centre 80.3%).
#
# 0.303 is the corpus's own mean in-band position (`y - floor(y)`), and the pack rows are weighted 3
# because 71 rows against 1389 need the help; both are measured knobs, not guesses.
#
# data/reform_library.csv holds those rows as 98 features plus the pack dan - no titles, no hashes.
P=dict(max_depth=3,n_estimators=300,learning_rate=0.04,min_samples_leaf=20,subsample=0.8,random_state=7)

# The target is the corpus label itself - the number benchmark.leoblack.top shows for a chart.
#
# That is a deliberate product decision, taken after measuring the alternative. The app displays
# floor(dp) and the REFORM packs are named by that floor, so a target of floor(label)+0.5 maximises
# whole-tier agreement (76.3% vs 68.8% at tiers 11-17 on this corpus, and 80.3% vs 54.9% on the
# REFORM library). But the corpus labels sit inside their bands rather than at the centre, so that
# placement leaves every chart ~0.3 dan above the number the site prints for it, and the owner of
# this engine asked for "the number matches what the site shows" instead.
#
# Fitting the label directly means: tiers 11-17 MAE 0.2197 / within 0.2 dan 60.6% (ISOR's own row on
# the same charts is 0.2221 / 56.9%), tiers 1-10 0.4447 / 27.0% (ISOR 0.5315 / 24.3%). The cost is
# pack-tier agreement on a calibration library whose labels are pack floors: 74.6% -> 54.9%. Both
# numbers are recorded in docs/developers/dan-isor-model-port.md; reverting is one line here plus a
# bench run, and the bench prints whole-tier agreement on every row so the trade stays visible.
P=dict(max_depth=3,n_estimators=300,learning_rate=0.04,min_samples_leaf=20,subsample=0.8,random_state=7)

# The target is the *centre* of the label's band, not the label.
#
# The app displays floor(dp), so the value that decides whether a chart shows the right dan is how
# far dp sits from the middle of the intended tier: at the centre every error below 0.5 dan keeps the
# tier. Fitting the raw label instead pulls dp to the labels' own mean position inside the band (0.19
# above the floor on this corpus), which is 0.3 below the centre and sits right on the boundary - it
# scored well on within-a-fifth but dropped the user's library from 74.6% to 54.9% whole-tier
# agreement. Centre-targeted, with grouped CV:
#   tiers 11-17  tier match 69.2% -> 76.3%,  MAE against the centre 0.399 -> 0.358
#   tiers 13-15  tier match 71.2% -> 77.3%,  MAE against the centre 0.378 -> 0.338
# and the mean correction is -0.14 dan rather than -0.34, so it barely moves charts that are already
# in the right place.
# low band check under grouped CV
gkf=GroupKFold(5); out=np.zeros(len(y))
for tr,te in gkf.split(X,y,groups):
    m=GBR(**P); m.fit(X[tr],y[tr]-got[tr]); out[te]=m.predict(X[te])+got[te]
for lo,hi in [(1,10),(11,12),(13,15),(16,18)]:
    m_=(y>=lo)&(y<=hi); e=np.abs(out[m_]-y[m_]); e0=np.abs(got[m_]-y[m_])
    print("dan %2d-%2d n=%4d  ours %.3f/%4.1f%%  boost(cv) %.3f/%4.1f%%"%(lo,hi,m_.sum(),e0.mean(),100*(e0<=.2).mean(),e.mean(),100*(e<=.2).mean()))
# final fit on everything
LIBRARY_WEIGHT = 3.0
library_path = 'tools/dan-fit/data/reform_library.csv'
lib_rows = list(csv.DictReader(open(library_path, newline='', encoding='utf-8')))
XL = np.array([[float(r[c]) for c in fcols] for r in lib_rows])
offL = np.array([float(r['official_dan']) for r in lib_rows])
preL = np.array([float(r['pre_dp']) for r in lib_rows])   # base dan with the model removed
pos = float(np.mean(y - np.floor(y)))
XL_weight = np.full(len(lib_rows), LIBRARY_WEIGHT)
print("library rows: %i, pack dan %.1f-%.1f, in-band position %.3f" % (len(lib_rows), offL.min(), offL.max(), pos))

# Charts the owner of this engine actually plays, exported from the app's calibration page. The
# library above has no chart longer than four minutes, and the corpus has sixteen rows in the 400 to
# 500 second band, so course/marathon charts used to be pure extrapolation - they read ~0.55 dan low
# on that library against +0.34 for the short ones. These rows are the only long-chart labels there
# are, so they get the same weight as the library.
user_path = 'tools/dan-fit/data/user_library.csv'
user_rows = list(csv.DictReader(open(user_path, newline='', encoding='utf-8')))
XU = np.array([[float(r[c]) for c in fcols] for r in user_rows])
offU = np.array([float(r['official_dan']) for r in user_rows])
preU = np.array([float(r['base_dp']) for r in user_rows])
XU_weight = np.full(len(user_rows), LIBRARY_WEIGHT)
print("user library rows: %i (%i over 4 minutes)" % (len(user_rows), sum(1 for r in user_rows if float(r['length_s']) > 240)))

Xa = np.vstack([X, XL, XU]); ta = np.r_[y, offL + pos, offU + pos]; base = np.r_[got, preL, preU]
wa = np.r_[np.ones(len(y)), XL_weight, XU_weight]
m = GBR(**P); m.fit(Xa, ta - base, sample_weight=wa)
print("init", m.init_, "lr", m.learning_rate)
trees=[]
for est in m.estimators_:
    t=est[0].tree_
    trees.append({
        "f":[int(v) for v in t.feature],
        "t":[round(float(v),6) for v in t.threshold],
        "l":[int(v) for v in t.children_left],
        "r":[int(v) for v in t.children_right],
        "v":[round(float(v[0][0])*m.learning_rate,6) for v in t.value],
    })
init=float(np.ravel(m.init_.constant_)[0])
model={"name":"interlude-dan-boost-v1","target":"residual over the current dan pipeline: labels on the bench corpus, pack band position on the REFORM library",
       "trained_rows":len(y),"features":len(fcols),"init":round(init,6),"trees":trees}
s=json.dumps(model,separators=(',',':'))
open('prelude/src/Calculator/Dan/config/dan_boost_model.json','w').write(s)
print("model bytes",len(s),"trees",len(trees),"nodes",sum(len(t['f']) for t in trees))
print("residual std",float((y-got).std()))
# how much the shipped model moves a chart (in-sample sanity)
corr=m.predict(X); print("corr mean %.3f min %.3f max %.3f"%(corr.mean(),corr.min(),corr.max()))

# what the new model does to the two libraries it was trained on, and to the long charts in particular
for name, Xs, offs, pres in (("reform library", XL, offL, preL), ("user library", XU, offU, preU)):
    final = pres + m.predict(Xs)
    tier = np.mean(np.floor(final) == np.floor(offs))
    err = final - (offs + pos)
    print("%s: whole-tier %.1f%%  bias vs convention %+.2f  |err| %.2f"%(name,100*tier,err.mean(),np.abs(err).mean()))
