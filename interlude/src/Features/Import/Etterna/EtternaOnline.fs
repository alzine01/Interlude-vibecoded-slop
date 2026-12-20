namespace Interlude.Features.Import.Etterna

open System
open System.Globalization
open System.IO
open System.Text
open Percyqaz.Data
open Prelude
open Prelude.Data

[<Json.AutoCodec>]
type EtternaOnlineTag =
    {
        [<Json.Optional>]
        name: string
    }

[<Json.AutoCodec>]
type EtternaOnlinePack =
    {
        id: int
        name: string
        play_count: int
        [<Json.Optional>]
        song_count: int
        [<Json.Optional>]
        contains_nsfw: bool
        [<Json.Optional>]
        size: string
        overall: float
        [<Json.Optional>]
        stream: float
        [<Json.Optional>]
        jumpstream: float
        [<Json.Optional>]
        handstream: float
        [<Json.Optional>]
        jacks: float
        [<Json.Optional>]
        chordjacks: float
        [<Json.Optional>]
        stamina: float
        [<Json.Optional>]
        technical: float
        [<Json.Optional>]
        tags: EtternaOnlineTag array
        [<Json.Optional>]
        banner_path: string
        [<Json.Optional>]
        bannerTinyThumb: string
        [<Json.Optional>]
        bannerSrcSet: string
        [<Json.Optional>]
        download: string
    }

[<Json.AutoCodec>]
type EtternaOnlineDifficulty =
    {
        id: int
        [<Json.Optional>]
        name: string
        msd: float
        [<Json.Optional>]
        keys: int
    }

[<Json.AutoCodec>]
type EtternaOnlinePackRef =
    {
        id: int
        [<Json.Optional>]
        name: string
    }

[<Json.AutoCodec>]
type EtternaOnlineSong =
    {
        id: int
        name: string
        [<Json.Optional>]
        subtitle: string
        [<Json.Optional>]
        artist: string
        [<Json.Optional>]
        author: string
        [<Json.Optional>]
        play_count: int
        [<Json.Optional>]
        length: float
        [<Json.Optional>]
        min_bpm: float
        [<Json.Optional>]
        max_bpm: float
        [<Json.Optional>]
        background: string
        [<Json.Optional>]
        banner: string
        [<Json.Optional>]
        backgroundTinyThumb: string
        [<Json.Optional>]
        backgroundSrcSet: string
        [<Json.Optional>]
        banner_path: string
        [<Json.Optional>]
        bannerTinyThumb: string
        [<Json.Optional>]
        bannerSrcSet: string
        [<Json.Optional>]
        difficulties: EtternaOnlineDifficulty array
        [<Json.Optional>]
        packs: EtternaOnlinePackRef array
    }

[<Json.AutoCodec>]
type EtternaOnlinePage =
    {
        current_page: int
        last_page: int
    }

[<Json.AutoCodec>]
type EtternaOnlineApiResponse =
    {
        data: EtternaOnlinePack array
        [<Json.Optional>]
        meta: EtternaOnlinePage
    }

[<Json.AutoCodec>]
type EtternaOnlinePackResponse = { data: EtternaOnlinePack }

[<Json.AutoCodec>]
type EtternaOnlineSongResponse =
    {
        data: EtternaOnlineSong array
        [<Json.Optional>]
        meta: EtternaOnlinePage
    }

/// EtternaOnline sends null for anything it hasn't filled in - an unrated chart has no msd, a song
/// can be missing its length and BPM entirely. Without these, one such value would make the whole
/// page of results fail to decode and the browser would show nothing at all
type private NullFloatCodec() =
    inherit Json.Codec<float>()

    override this.To(_: Json.Context) =
        fun (f: float) -> Percyqaz.Data.JSON.Number(f.ToString CultureInfo.InvariantCulture)

    override this.From(_: Json.Context) =
        fun _ json ->
            match json with
            | JSON.String s
            | JSON.Number s ->
                match Double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture) with
                | true, v -> v
                | _ -> 0.0
            | _ -> 0.0

    override this.Default(_: Json.Context) = fun () -> 0.0

type private NullIntCodec() =
    inherit Json.Codec<int>()

    override this.To(_: Json.Context) =
        fun (i: int) -> Percyqaz.Data.JSON.Number(i.ToString CultureInfo.InvariantCulture)

    override this.From(_: Json.Context) =
        fun _ json ->
            match json with
            | JSON.String s
            | JSON.Number s ->
                match Int32.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture) with
                | true, v -> v
                | _ -> 0
            | _ -> 0

    override this.Default(_: Json.Context) = fun () -> 0

type private NullBoolCodec() =
    inherit Json.Codec<bool>()

    override this.To(_: Json.Context) = fun (b: bool) -> Percyqaz.Data.JSON.Bool b

    override this.From(_: Json.Context) =
        fun _ json ->
            match json with
            | JSON.Bool b -> b
            | JSON.String s -> s.Trim().ToLowerInvariant() = "true"
            | _ -> false

    override this.Default(_: Json.Context) = fun () -> false

/// A page of songs, including the ones EtternaOnline didn't let us read
type EtternaSongPage =
    {
        songs: EtternaOnlineSong array
        /// How many songs the page listed, readable or not - this is what decides if there are more pages
        listed: int
        /// A short description of each song that couldn't be read
        skipped: string list
    }

module EtternaError =

    /// Decode failures are wrapped a few layers deep, so dig out the message that says what went wrong
    let describe (err: exn) : string =
        let rec deepest (e: exn) (found: string) : string =
            if isNull e then
                found
            else
                let message = if isNull e.Message then "" else e.Message.Trim()
                let found = if message = "" then found else message
                deepest e.InnerException found

        let text =
            match (if isNull err then "" else deepest err "") with
            | "" -> (if isNull err then "Unknown error" else err.GetType().Name)
            | message -> message

        if text.Length > 140 then text.Substring(0, 140) + "…" else text

/// EtternaOnline leaves unset fields as null, which every string in the UI has to survive
module EtternaText =

    let t (s: string) : string = if isNull s then "" else s

/// Reads the fields that EtternaOnline may or may not fill in, without null checks everywhere else
module EtternaPack =

    let tags (pack: EtternaOnlinePack) : string list =
        if isNull pack.tags then
            []
        else
            pack.tags
            |> Array.choose(fun t -> if isNull t.name || t.name = "" then None else Some t.name)
            |> List.ofArray

    /// The skill ratings of a pack, in the order the stats panel lists them
    let skills (pack: EtternaOnlinePack) : (string * float) list =
        [
            "Overall", pack.overall
            "Stream", pack.stream
            "Jumpstream", pack.jumpstream
            "Handstream", pack.handstream
            "Jacks", pack.jacks
            "Chordjacks", pack.chordjacks
            "Stamina", pack.stamina
            "Technical", pack.technical
        ]

module EtternaSong =

    let difficulties (song: EtternaOnlineSong) : EtternaOnlineDifficulty array =
        if isNull song.difficulties then [||] else song.difficulties

    /// Keys of the first chart, e.g. 4 for 4K - packs can mix keymodes, the badge shows the first
    let keymode (song: EtternaOnlineSong) : int =
        match difficulties song |> Array.tryHead with
        | Some d when d.keys > 0 -> d.keys
        | _ -> 0

    /// The hardest chart's MSD, which is what the pack listing badges show
    let best_msd (song: EtternaOnlineSong) : float option =
        let difficulties = difficulties song

        if difficulties.Length = 0 then
            None
        else
            Some(difficulties |> Array.map _.msd |> Array.max)

    let length_string (song: EtternaOnlineSong) : string =
        if song.length <= 0.0 then
            ""
        else
            let total_seconds = int song.length
            sprintf "%i:%02i" (total_seconds / 60) (total_seconds % 60)

    let bpm_string (song: EtternaOnlineSong) : string =
        if song.max_bpm <= 0.0 then
            ""
        elif abs (song.max_bpm - song.min_bpm) < 0.01 then
            sprintf "%.2f BPM" song.max_bpm
        else
            sprintf "%.0f-%.0f BPM" song.min_bpm song.max_bpm

/// Everything the browser pages pull from EtternaOnline
module EtternaOnline =

    let private api = "https://api.etternaonline.com/api"

    /// A json reader that survives the nulls EtternaOnline sends for values it hasn't filled in
    let private json =
        let settings =
            {
                Json.Settings.Default with
                    AllowNullStrings = true
                    AllowNullArrays = true
            }

        Json(settings).WithCodec<NullFloatCodec>().WithCodec<NullIntCodec>().WithCodec<NullBoolCodec>().WithDefaults()

    let download_json_async<'T> (url: string) : Async<WebResult<'T>> =
        async {
            match! WebServices.download_string.RequestAsync(url) with
            | WebResult.Ok text ->
                match json.FromString<'T> text with
                | Ok parsed -> return WebResult.Ok parsed
                | Error err -> return WebResult.Exception(err)
            | WebResult.HttpError code -> return WebResult.HttpError code
            | WebResult.Exception err -> return WebResult.Exception err
        }

    /// The song list used to fail as a whole when a single song had a value we couldn't read, which
    /// hid the entire pack - so a failed page is retried song by song and whatever can be read is kept
    let private decode_song_page (text: string) : Result<EtternaSongPage, exn> =
        match json.FromString<EtternaOnlineSongResponse> text with
        | Ok response ->
            let songs = if isNull response.data then [||] else response.data

            Ok
                {
                    songs = songs
                    listed = songs.Length
                    skipped = []
                }
        | Error whole ->
            match json.FromString<JSON> text with
            | Ok (JSON.Object fields) ->
                match fields.TryFind "data" with
                | Some (JSON.Array song_values) ->
                    let mutable skipped = []

                    let songs =
                        song_values
                        |> List.choose (fun value ->
                            match json.FromJson<EtternaOnlineSong> value with
                            | Ok song -> Some song
                            | Error err ->
                                skipped <- EtternaError.describe err :: skipped
                                None
                        )

                    if songs.IsEmpty then
                        Error whole
                    else
                        Percyqaz.Common.Logging.Warn
                            "%i of %i songs in this page couldn't be read: %s"
                            skipped.Length
                            song_values.Length
                            (skipped |> List.truncate 3 |> String.concat "; ")

                        Ok
                            {
                                songs = Array.ofList songs
                                listed = song_values.Length
                                skipped = skipped |> List.truncate 5
                            }
                | _ -> Error whole
            | _ -> Error whole

    let download_song_page_async (url: string) : Async<WebResult<EtternaSongPage>> =
        async {
            match! WebServices.download_string.RequestAsync(url) with
            | WebResult.Ok text ->
                match decode_song_page text with
                | Ok page -> return WebResult.Ok page
                | Error err -> return WebResult.Exception(err)
            | WebResult.HttpError code -> return WebResult.HttpError code
            | WebResult.Exception err -> return WebResult.Exception err
        }

    let packs_url (query: string) (sort: string) (descending: bool) (page: int) : string =
        sprintf
            "%s/packs?page=%i&limit=36&sort=%s%s%s"
            api
            (page + 1)
            (if descending then "-" else "")
            sort
            (if query = "" then "" else "&filter[search]=" + System.Net.WebUtility.UrlEncode(query))

    /// Pulls the first served url out of a srcset like "https://…512_160.webp 512w, data:… 32w"
    let private srcset_url (srcset: string) : string =
        match srcset.IndexOf "http" with
        | -1 -> ""
        | i ->
            let rest = srcset.Substring i

            match rest.IndexOf " " with
            | -1 -> rest
            | j -> rest.Substring(0, j)

    /// The places a piece of artwork might live - the main conversion file can be missing while the
    /// responsive variant is still there, so both are worth trying
    let image_candidates (path: string) (srcset: string) : string list =
        let main = EtternaText.t path
        let responsive = EtternaText.t srcset |> srcset_url

        [
            if main <> "" then
                yield main

            if responsive <> "" && responsive <> main then
                yield responsive
        ]

    let songs_url (pack_id: int) (page: int) : string =
        sprintf "%s/packs/%i/songs?page=%i&limit=50" api pack_id (page + 1)

    let page_url (pack_id: int) : string = sprintf "https://etternaonline.com/packs/%i" pack_id

    /// EtternaOnline only serves .webp art, which this engine can't decode - but every image
    /// comes with a tiny preview that is an svg wrapping an embedded jpeg, so pull the jpeg out
    let private payload_after (prefix: string) (text: string) : string option =
        match text.IndexOf prefix with
        | -1 -> None
        | i ->
            let start = i + prefix.Length

            let stop =
                match text.IndexOfAny([| '"'; '\''; ')'; ' ' |], start) with
                | -1 -> text.Length
                | j -> j

            if stop <= start then None else Some(text.Substring(start, stop - start))

    let bitmap_from_tiny_thumb (thumb: string) : Bitmap option =
        let decode () : Bitmap option =
            try
                match payload_after "base64," thumb with
                | None -> None
                | Some svg_payload ->
                    let svg = Encoding.UTF8.GetString(Convert.FromBase64String(svg_payload))

                    match payload_after "data:image/jpeg;base64," svg with
                    | None -> None
                    | Some jpeg_payload ->
                        let bytes = Convert.FromBase64String(jpeg_payload)
                        Bitmap.from_stream true (new MemoryStream(bytes))
            with err ->
                Percyqaz.Common.Logging.Debug "Couldn't decode a pack thumbnail: %O" err
                None

        if String.IsNullOrEmpty thumb then None else decode ()

/// The engine's image library can't decode .webp, which is all EtternaOnline serves, so these go
/// through Skia - it bundles a webp decoder and hands back plain pixels for the engine to upload
module EtternaImages =

    let private client =
        let c = new System.Net.Http.HttpClient()
        c.DefaultRequestHeaders.Add("User-Agent", "Interlude")
        c

    /// A page of results asks for a dozen or more images at once, which is how the API ends up
    /// rate limiting us - so only a few downloads are allowed to be in flight at a time
    let private download_slots = new System.Threading.SemaphoreSlim(4, 4)

    let private download (url: string) : Async<byte[] option> =
        async {
            let mutable attempt = 0
            let mutable result = None

            // one bad response shouldn't leave a card without its art for the rest of the session
            while result.IsNone && attempt < 3 do
                attempt <- attempt + 1
                do! download_slots.WaitAsync() |> Async.AwaitTask

                try
                    try
                        let! bytes = client.GetByteArrayAsync url |> Async.AwaitTask
                        result <- Some bytes
                    with err ->
                        Percyqaz.Common.Logging.Debug "Artwork fetch attempt %i failed for %s: %O" attempt url err
                        do! Async.Sleep(300 * attempt)
                finally
                    download_slots.Release() |> ignore

            if result.IsNone then
                Percyqaz.Common.Logging.Error "Couldn't fetch artwork from %s after %i attempts" url attempt

            return result
        }

    let webp_to_bitmap (bytes: byte[]) : Bitmap option =
        try
            let source = SkiaSharp.SKBitmap.Decode bytes

            if isNull source then
                None
            else
                let width = source.Width
                let height = source.Height
                let rgba = if width > 0 && height > 0 then source.Copy(SkiaSharp.SKColorType.Rgba8888) else null
                source.Dispose()

                if isNull rgba then
                    None
                else
                    let pixels: byte array = rgba.Bytes
                    rgba.Dispose()

                    if pixels.Length < width * height * 4 then
                        None
                    else
                        Some(SixLabors.ImageSharp.Image.LoadPixelData<SixLabors.ImageSharp.PixelFormats.Rgba32>(pixels, width, height))
        with err ->
            Percyqaz.Common.Logging.Error "Couldn't decode a webp image: %O" err
            None

    /// Trims artwork down to a wide strip without stretching it, so banners and cards keep the
    /// shape of the original image instead of being squeezed into a letterbox
    let crop_band (ratio: float32) (image: Bitmap) : Bitmap =
        let height = int (float32 image.Width / ratio)

        if height <= 0 || image.Height <= height then
            image.Clone()
        else
            let top = (image.Height - height) / 2
            let cropped = new Bitmap(image.Width, height)

            for y in 0 .. height - 1 do
                for x in 0 .. image.Width - 1 do
                    cropped.[x, y] <- image.[x, top + y]

            cropped

    /// Some hosts also keep the unconverted file around - if so the engine can read that itself
    let private decode_with_engine (bytes: byte[]) : Bitmap option =
        try
            Bitmap.from_stream true (new MemoryStream(bytes))
        with err ->
            Percyqaz.Common.Logging.Debug "Couldn't decode an image: %O" err
            None

    let private alternate_urls (url: string) : string list =
        if url.EndsWith(".webp", System.StringComparison.OrdinalIgnoreCase) then
            let stem = url.Substring(0, url.Length - 5)
            [ stem + ".jpg"; stem + ".png" ]
        else
            []

    /// Decodes the full size artwork, falling back to the inline preview if that's all there is.
    /// The flag says whether the result is the real image or just the 32 pixel preview, because
    /// the preview can't be blown up to fill a card without looking like mush
    let load (urls: string list) (tiny_thumb: string) : Async<(Bitmap * bool) option> =
        let preview () =
            EtternaOnline.bitmap_from_tiny_thumb tiny_thumb |> Option.map(fun bitmap -> bitmap, false)

        async {
            let mutable decoded = None
            let mutable remaining = urls |> List.filter(fun url -> url <> "" && not (isNull url))

            while decoded.IsNone && not remaining.IsEmpty do
                let url = remaining.Head
                remaining <- remaining.Tail
                let! bytes = download url

                match bytes with
                | Some bytes ->
                    match webp_to_bitmap bytes with
                    | Some bitmap -> decoded <- Some bitmap
                    | None ->
                        for alternate in alternate_urls url do
                            if decoded.IsNone then
                                let! alternate_bytes = download alternate

                                match alternate_bytes with
                                | Some alternate_bytes -> decoded <- decode_with_engine alternate_bytes
                                | None -> ()
                | None -> ()

            match decoded with
            | Some bitmap -> return Some(bitmap, true)
            | None -> return preview ()
        }
