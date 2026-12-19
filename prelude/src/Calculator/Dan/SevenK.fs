namespace Prelude.Calculator.Dan

open System

module SevenK =

    let private means_doc = lazy (Config.load_json "sr_means_7k.json")

    let private medians () : float array option =
        match means_doc.Value with
        | None -> None
        | Some doc ->
            match doc.RootElement.TryGetProperty("general") with
            | false, _ -> None
            | true, general ->
                let values =
                    [|
                        for key in DanOrder.SEVENK_KEYS do
                            match general.TryGetProperty(key) with
                            | true, slot ->
                                match Config.try_get_float (slot, "median") with
                                | Some m -> yield m
                                | None -> ()
                            | _ -> ()
                    |]

                if values.Length = DanOrder.SEVENK_TIER_COUNT then
                    Some values
                else
                    None

    let private boundaries (medians: float array) : (float * float * int) array =
        let n = medians.Length

        [|
            for i = 0 to n - 2 do
                let lo = (medians.[i] + medians.[i + 1]) / 2.0

                let hi =
                    if i + 2 < n then
                        (medians.[i + 1] + medians.[i + 2]) / 2.0
                    else
                        medians.[i + 1] + (medians.[i + 1] - medians.[i])

                yield lo, hi, i
        |]

    let private sr_to_dp (sr: float, medians: float array) : float * int * bool =
        let bounds = boundaries medians

        if bounds.Length = 0 then
            0.0, 0, false
        else
            let first_lo, _, _ = bounds.[0]
            let last_lo, last_hi, _ = bounds.[bounds.Length - 1]

            if sr < first_lo then
                0.0, 0, false
            elif sr >= last_hi then
                let last_idx = DanOrder.SEVENK_TIER_COUNT - 1
                let hi_sr = max last_hi (sr + 0.01)
                let t = if hi_sr > last_lo then (sr - last_lo) / (hi_sr - last_lo) else 0.5
                float last_idx + t, last_idx, true
            else
                let mutable best_idx = 11
                let mutable dp = 11.0
                let mutable found = false

                for lo, hi, idx in bounds do
                    if not found && lo <= sr && sr < hi then
                        let t = if hi > lo then (sr - lo) / (hi - lo) else 0.5
                        dp <- float idx + t
                        best_idx <- idx
                        found <- true

                dp, best_idx, false

    let analyze (sunny: Sunny.Result) : float * DanTier * DanSublevel =
        match medians () with
        | None ->
            let dp = Math.Round(max 0.0 (min 14.99 sunny.Sr), 2)
            let idx = max 0 (min (DanOrder.SEVENK_TIER_COUNT - 1) (int (floor dp)))
            dp, DanTier.SevenK idx, Format.sublevel_from_dp dp
        | Some meds ->
            let dp_raw, best_idx, beyond = sr_to_dp (sunny.Sr, meds)
            let dp = Math.Round(dp_raw, 2)

            if beyond then
                dp, DanTier.SevenK (DanOrder.SEVENK_TIER_COUNT - 1), DanSublevel.Beyond
            else
                let idx = max 0 (min (DanOrder.SEVENK_TIER_COUNT - 1) best_idx)
                dp, DanTier.SevenK idx, Format.sublevel_from_dp dp
