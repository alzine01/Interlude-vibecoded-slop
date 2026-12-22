namespace Prelude.Calculator

open System
open Prelude
open Prelude.Charts

type Difficulty =
    {
        NoteDifficulty: NoteDifficulty array array
        Strains: RowStrain array
        Variety: float32 array
        Hands: RowStrainV2 array
        Overall: float32
    }

module Difficulty =

    let CURVE_POWER = 0.6f
    let CURVE_SCALE = 0.4056f
    /// The top 2500 notes get special weightings
    let MOST_IMPORTANT_NOTES = 2500.0f
    /// Weightings for the values are calculated by this formula
    /// x = % position through the top 2500 from 0.0 - 1.0
    /// Values below the top 2500 always have x = 0.0
    let WEIGHTING_CURVE x = 0.002f + x ** 4.0f

    /// Calculates a single number to represent a set of difficulty data points
    /// This number represents how a player would "perceive" the difficulty overall
    /// Perception is not a concrete term, so I've ruled: In my experience players perception is concentrated on the very hardest parts of a chart
    let weighted_overall_difficulty (data: float32 seq) : float32 =

        let data_array = data |> Seq.sort |> Array.ofSeq
        let length = float32 data_array.Length

        let mutable weight = 0.0f
        let mutable total = 0.0f

        for i = 0 to data_array.Length - 1 do
            let w = WEIGHTING_CURVE ((float32 i + MOST_IMPORTANT_NOTES - length) / MOST_IMPORTANT_NOTES |> max 0.0f)
            weight <- weight + w
            total <- total + data_array.[i] * w

        // Final transform on the weighted average: Power and rescale it to some arbitrary scale people like and are used to
        MathF.Pow(total / weight, CURVE_POWER) * CURVE_SCALE

    let private calculate_uncached (rate: Rate, note_data: NoteData) : Difficulty =
        let note_difficulty = NoteDifficulty.calculate_note_ratings (rate, note_data)
        let variety = Variety.calculate_variety (rate, note_data) note_difficulty
        let physical_data = Strain.calculate_finger_strains (rate, note_data) note_difficulty
        let hands = Strain.calculate_hand_strains (rate, note_data) note_difficulty
        let physical = weighted_overall_difficulty (physical_data |> Seq.map _.StrainV1Notes |> Seq.concat |> Seq.filter (fun x -> x > 0.0f))

        {
            NoteDifficulty = note_difficulty
            Strains = physical_data
            Variety = variety
            Hands = hands
            Overall = if Single.IsFinite physical then physical else 0.0f
        }

    let calculate = calculate_uncached |> cached

    let color (rating: float32) : Color =
        let red = int(rating * 0.1f * 255.0f) |> min 255 |> max 0
        let green = 255 - red
        let blue = int(rating * 0.1f * 255.0f - 255.0f) |> min 255 |> max 0

        Color.FromArgb(red, green, blue)

    /// Etterna's colouring for MSD and SSR values, taken from its theme's `byMSD`:
    /// `HSV(max(95 - (msd / 40) * 150, -50), 0.9, 0.9)`. Hue falls from a yellow-green at 0 through
    /// yellow, orange and red, bottoming out in magenta at 40 and beyond.
    /// This is deliberately separate from `color`, which is Interlude's own difficulty colouring.
    let msd_color (msd: float32) : Color =
        let hue = ((max (95.0 - (float msd / 40.0) * 150.0) -50.0) % 360.0 + 360.0) % 360.0
        let saturation = 0.9
        let value = 0.9
        let h = hue / 60.0
        let sector = int (Math.Floor h)
        let f = h - float sector
        let p = value * (1.0 - saturation)
        let q = value * (1.0 - saturation * f)
        let t = value * (1.0 - saturation * (1.0 - f))

        let red, green, blue =
            match sector with
            | 0 -> value, t, p
            | 1 -> q, value, p
            | 2 -> p, value, t
            | 3 -> p, q, value
            | 4 -> t, p, value
            | _ -> value, p, q

        Color.FromArgb(255, int (red * 255.0), int (green * 255.0), int (blue * 255.0))