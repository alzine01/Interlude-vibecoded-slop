namespace Interlude.Features.Import.Osu

open System
open System.Globalization
open Percyqaz.Data

[<Json.AutoCodec>]
type MinoBeatmap =
    {
        id: int
        difficulty_rating: float
        cs: float
        version: string
        mode: string
        /// osu! sends these as whole numbers, the fuzzy mirror sometimes leaves them out
        [<Json.Optional>]
        hit_length: float option
        [<Json.Optional>]
        total_length: float option
        [<Json.Optional>]
        bpm: float option
    }

[<Json.AutoCodec>]
type MinoBeatmapSet =
    {
        id: int
        artist: string
        title: string
        creator: string
        favourite_count: int
        play_count: int
        status: string
        beatmaps: MinoBeatmap array
        [<Json.Optional>]
        bpm: float option
        /// Genre, language and community rating are kept as raw JSON because a mirror that returns a
        /// shape other than osu!'s shouldn't take the whole search down with it
        [<Json.Optional>]
        genre: JSON option
        [<Json.Optional>]
        language: JSON option
        /// osu!'s own genre/language ids, which the API sends alongside the names (or instead of
        /// them). Kept as raw JSON for the same reason as the names above.
        [<Json.Optional>]
        genre_id: JSON option
        [<Json.Optional>]
        language_id: JSON option
        [<Json.Optional>]
        rating: JSON option
        [<Json.Optional>]
        submitted_date: string option
    }

type MinoBeatmapSearch = MinoBeatmapSet array

/// Readers for the fields that are allowed to be missing or oddly shaped
module MinoField =

    /// osu! sends `{ "id": 3, "name": "Anime" }`, so the name is what's worth showing
    let named (value: JSON option) : string option =
        match value with
        | Some (JSON.Object fields) ->
            match fields.TryFind "name" with
            | Some (JSON.String name) -> Some name
            | _ -> None
        | Some (JSON.String name) -> Some name
        | _ -> None

    let number (value: JSON option) : float option =
        match value with
        | Some (JSON.Number raw) ->
            match Double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture) with
            | true, parsed -> Some parsed
            | _ -> None
        | _ -> None

    /// osu!'s numeric ids for genre and language, when the mirror sends them
    let identifier (value: JSON option) : int option = number value |> Option.map int

    /// Falls back through whichever length the mirror actually gave us
    let length (beatmap: MinoBeatmap) : float option =
        match beatmap.hit_length, beatmap.total_length with
        | Some hit, _ when hit > 0.0 -> Some hit
        | _, Some total when total > 0.0 -> Some total
        | Some hit, _ -> Some hit
        | _ -> None
