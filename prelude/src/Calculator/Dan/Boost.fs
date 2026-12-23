namespace Prelude.Calculator.Dan

open System.Text.Json

/// A gradient-boosted residual model over the ridge feature vector.
///
/// The ridge contract (`Ridge.feature_vector`) already carries everything the physics pipeline
/// measures, but a single global linear correction can only express one direction per feature. The
/// corpus labels disagree with that linear fit in a structured way - which is what the corpus is
/// for. This layer is fitted offline (`tools/dan-fit`) on the dan-bench corpus against the same
/// feature vector the engine computes at run time, and predicts that residual with 300 depth-3
/// trees, so the whole feature engineering stays in one place and the model stays inspectable.
///
/// The target is the *centre* of the label's band (`floor(label) + 0.5`), not the label: the app
/// displays `floor(dp)`, so the placement that keeps the tier is the middle of the band, and fitting
/// the raw label instead puts dp on the boundary. Cross-validated with folds grouped by chart (so a
/// rate variant of a chart is never in a different fold from its base) that takes whole-tier
/// agreement from 69.2% to 76.3% at dan 11-17 (13-15: 71.2% to 77.3%) and MAE against the band centre
/// from 0.399 to 0.358 (13-15: 0.378 to 0.338), for a mean move of -0.14 dan. The model file is
/// `config/dan_boost_model.json`, 90 KB, no runtime dependencies.
module Boost =

    type private Tree =
        {
            Feature: int array
            Threshold: float array
            Left: int array
            Right: int array
            Value: float array
        }

    type private Model =
        {
            Features: int
            Init: float
            Trees: Tree array
        }

    let DEFAULT_MODEL = "dan_boost_model.json"

    let private model_file = ref DEFAULT_MODEL
    let private loaded: (string * Model option) option ref = ref None

    let private int_array (e: JsonElement) : int array =
        e.EnumerateArray() |> Seq.map (fun x -> x.GetInt32()) |> Array.ofSeq

    let private float_array (e: JsonElement) : float array =
        e.EnumerateArray() |> Seq.map (fun x -> x.GetDouble()) |> Array.ofSeq

    let private parse_tree (e: JsonElement) : Tree =
        {
            Feature = int_array (e.GetProperty "f")
            Threshold = float_array (e.GetProperty "t")
            Left = int_array (e.GetProperty "l")
            Right = int_array (e.GetProperty "r")
            Value = float_array (e.GetProperty "v")
        }

    let private parse_model (e: JsonElement) : Model =
        {
            Features = e.GetProperty("features").GetInt32()
            Init = e.GetProperty("init").GetDouble()
            Trees = e.GetProperty("trees").EnumerateArray() |> Seq.map parse_tree |> Array.ofSeq
        }

    /// Empty means "back to the shipped default" - never a no-op, for the same reason as
    /// `Ridge.select_model`.
    let select_model (file_name: string) : unit =
        let target = if file_name = "" then DEFAULT_MODEL else file_name

        if target <> model_file.Value then
            model_file.Value <- target
            loaded.Value <- None

    let private current_model () : Model option =
        match loaded.Value with
        | Some (name, m) when name = model_file.Value -> m
        | _ ->
            let m =
                try
                    match Config.load_json model_file.Value with
                    | Some doc ->
                        let m = parse_model doc.RootElement
                        doc.Dispose()
                        Some m
                    | None -> None
                with _ ->
                    None

            loaded.Value <- Some(model_file.Value, m)
            m

    let is_available () : bool = (current_model ()).IsSome

    /// Correction in dan for one chart, 0.0 when the model is missing or the vector is too short.
    let correction (features: float array) : float =
        match current_model () with
        | Some model when features.Length >= model.Features ->
            let mutable corr = model.Init

            for tree in model.Trees do
                let mutable node = 0
                let mutable moving = true

                while moving do
                    let left = tree.Left.[node]

                    if left < 0 then
                        moving <- false
                    else
                        let f = tree.Feature.[node]
                        node <- if features.[f] <= tree.Threshold.[node] then left else tree.Right.[node]

                corr <- corr + tree.Value.[node]

            // The corpus never asks for more than about 1.2 dan and a runaway correction would be a
            // worse failure than a missed one, so the layer is capped.
            max -1.2 (min 1.2 corr)
        | _ -> 0.0
