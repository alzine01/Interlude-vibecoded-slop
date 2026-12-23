namespace Prelude.Calculator.Dan

open Prelude

[<RequireQualifiedAccess>]
type DanSublevel =
    | Low
    | MidLow
    | Mid
    | MidHigh
    | High
    | Beyond

[<RequireQualifiedAccess>]
type DanTier =
    | Numeric of int
    | Letter of string
    | Ln of int
    | SevenK of int

type DanDebug =
    {
        Family: string
        SkKey: string
        Od: float
        Rate: float
        RawSr: float
        ModSr: float
        ChokeNps: float
        MsdOverall: float
        HasMsd: bool
        MsdError: string
        HasBio: bool
        LnRatio: float
        JackDensity: float
        JumpRatio: float
        DpSr: float
        DpChoke: float
        DpMsd: float
        WSr: float
        WChoke: float
        WMsd: float
        TriangDp: float
        BaseDp: float
        RidgeCorr: float
        /// the model's own feature vector for this chart, for offline fitting. Empty when there is
        /// no model or no biomechanical analysis to feed it.
        RidgeFeatures: float array
        /// what the boosted residual layer added, for the bench and the calibration export
        BoostCorr: float
        FinalDp: float
    }

type DanResult =
    {
        Tier: DanTier
        Sublevel: DanSublevel
        IsLn: bool
        Dp: float
        Sr: float
        Accent: Color
        Debug: DanDebug option
    }

module DanOrder =

    let RICE_SHORT: string array =
        [|
            "1"
            "2"
            "3"
            "4"
            "5"
            "6"
            "7"
            "8"
            "9"
            "10"
            "α"
            "β"
            "γ"
            "δ"
            "ε"
            "ζ"
            "η"
            "θ"
            "ι"
            "κ"
        |]

    let RICE_KEYS: string array =
        [|
            "1st"
            "2nd"
            "3rd"
            "4th"
            "5th"
            "6th"
            "7th"
            "8th"
            "9th"
            "10th"
            "Alpha"
            "Beta"
            "Gamma"
            "Delta"
            "Epsilon"
            "Zeta"
            "Eta"
            "Theta"
            "Iota"
            "Kappa"
        |]

    let SEVENK_KEYS: string array =
        [|
            "0th"
            "1st"
            "2nd"
            "3rd"
            "4th"
            "5th"
            "6th"
            "7th"
            "8th"
            "9th"
            "10th"
            "Gamma"
            "Azimuth"
            "Zenith"
            "Stellium"
        |]

    let SEVENK_SHORT: string array =
        [|
            "0"
            "1"
            "2"
            "3"
            "4"
            "5"
            "6"
            "7"
            "8"
            "9"
            "10"
            "γ"
            "ψ"
            "ζ"
            "★"
        |]

    let LN_STAGE_COUNT = 16
    let SEVENK_TIER_COUNT = 15
