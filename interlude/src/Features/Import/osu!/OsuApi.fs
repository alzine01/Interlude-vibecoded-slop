namespace Interlude.Features.Import.Osu

open System
open System.IO
open System.Net
open System.Net.Http
open System.Net.Http.Headers
open System.Text
open System.Text.Json
open Percyqaz.Common
open Percyqaz.Data
open Prelude
open Prelude.Data

/// Extra information about a beatmapset that the search results don't carry
type OsuBeatmapsetDetails =
    {
        CoverUrl: string
        Bpm: float
        Description: string
        CommentsCount: int
        Tags: string
        Source: string
        Genre: string
        Language: string
        Packs: string array
        Nominators: string array
        RankedDate: string
        SubmittedDate: string
        Rating: float
    }

type OsuComment =
    {
        Username: string
        Message: string
        Votes: int
        Replies: int
    }

/// The osu! oauth client credentials, kept out of options.json because they're a secret
[<Json.AutoCodec(false)>]
type OsuApiCredentials =
    {
        mutable ClientId: string
        mutable ClientSecret: string
    }

    static member Default = { ClientId = ""; ClientSecret = "" }

    static member Location: string = Path.Combine(get_game_folder "Data", "osu-api.json")

    static member Load() : OsuApiCredentials =
        if File.Exists OsuApiCredentials.Location then
            match JSON.FromFile OsuApiCredentials.Location with
            | Ok credentials -> credentials
            | Error err ->
                Logging.Warn "Could not read osu! api credentials from %s: %O" OsuApiCredentials.Location err
                OsuApiCredentials.Default
        else
            OsuApiCredentials.Default

    member this.Save() : unit = JSON.ToFile (OsuApiCredentials.Location, true) this

module private OsuJson =

    let try_prop (name: string) (element: JsonElement) : JsonElement option =
        match element.TryGetProperty name with
        | true, value when value.ValueKind <> JsonValueKind.Null -> Some value
        | _ -> None

    let string_prop (name: string) (element: JsonElement) : string =
        match try_prop name element with
        | Some value when value.ValueKind = JsonValueKind.String ->
            match value.GetString() with
            | null -> ""
            | s -> s
        | _ -> ""

    let float_prop (name: string) (element: JsonElement) : float =
        match try_prop name element with
        | Some value when value.ValueKind = JsonValueKind.Number -> value.GetDouble()
        | _ -> 0.0

    let int_prop (name: string) (element: JsonElement) : int = int (float_prop name element)

    /// Strips the most common bbcode and html so a description reads as plain text
    let strip_bbcode (text: string) : string =
        let mutable result = text

        for tag in
            [
                "[b]"; "[/b]"; "[i]"; "[/i]"; "[u]"; "[/u]"; "[centre]"; "[/centre]"; "[center]"; "[/center]"
                "[spoiler]"; "[/spoiler]"; "[quote]"; "[/quote]"; "[list]"; "[/list]"; "[*]"
            ] do
            result <- result.Replace(tag, "")

        // the mirror sends descriptions as html, the official api as bbcode - strip whichever we got
        let builder = StringBuilder()
        let mutable in_tag = false

        for c in result do
            if c = '<' then
                in_tag <- true
            elif c = '>' then
                in_tag <- false
                builder.Append ' ' |> ignore
            elif not in_tag then
                builder.Append c |> ignore

        builder
            .ToString()
            .Replace("&nbsp;", " ")
            .Replace("&amp;", "&")
            .Replace("&quot;", "\"")
            .Replace("&#039;", "'")
            .Replace("&lt;", "<")
            .Replace("&gt;", ">")
            .Replace("\r\n", "\n")
            .Trim()

/// Cover art for a beatmapset, cached on disk one file per set
module OsuImages =

    let private folder = Path.Combine(get_game_folder "Downloads", "osu-covers")

    let cover_url (beatmapset_id: int) : string =
        sprintf "https://assets.ppy.sh/beatmaps/%i/covers/cover.jpg" beatmapset_id

    /// Trims a 16:9 cover down to the wide band the details page banner draws it in
    let private crop_to_band (image: Bitmap) : Bitmap =
        let band_height = image.Width / 6

        if band_height <= 0 || band_height > image.Height then
            image
        else
            let top = (image.Height - band_height) / 2
            let cropped = new Bitmap(image.Width, band_height)

            for y in 0 .. band_height - 1 do
                for x in 0 .. image.Width - 1 do
                    cropped.[x, y] <- image.[x, top + y]

            image.Dispose()
            cropped

    let get_cover (beatmapset_id: int) : Async<Bitmap option> =
        async {
            Directory.CreateDirectory folder |> ignore
            let path = Path.Combine(folder, sprintf "%i.jpg" beatmapset_id)

            try
                if File.Exists path then
                    let stream = File.Open(path, FileMode.Open)
                    return! Bitmap.from_stream_async true stream
                else
                    match! WebServices.download_image.RequestAsync(cover_url beatmapset_id) with
                    | Some image ->
                        let band = crop_to_band image
                        let clone = band.Clone()
                        ImageServices.save_image_jpg.Request((band, path), band.Dispose)
                        return Some clone
                    | None -> return None
            with err ->
                Logging.Warn "Could not load cover art for beatmapset %i: %O" beatmapset_id err
                return None
        }

    let private thumbnail_folder = Path.Combine(folder, "card")

    let card_url (beatmapset_id: int) : string =
        sprintf "https://assets.ppy.sh/beatmaps/%i/covers/card.jpg" beatmapset_id

    /// Trims a cover down to a square for the little thumbnails in search results
    let private crop_to_square (image: Bitmap) : Bitmap =
        let size = min image.Width image.Height

        if size <= 0 then
            image
        else
            let left = (image.Width - size) / 2
            let top = (image.Height - size) / 2

            if left = 0 && top = 0 && size = image.Width then
                image
            else
                let cropped = new Bitmap(size, size)

                for y in 0 .. size - 1 do
                    for x in 0 .. size - 1 do
                        cropped.[x, y] <- image.[left + x, top + y]

                image.Dispose()
                cropped

    let get_thumbnail (beatmapset_id: int) : Async<Bitmap option> =
        async {
            Directory.CreateDirectory thumbnail_folder |> ignore
            let path = Path.Combine(thumbnail_folder, sprintf "%i.jpg" beatmapset_id)

            try
                if File.Exists path then
                    let stream = File.Open(path, FileMode.Open)
                    return! Bitmap.from_stream_async true stream
                else
                    match! WebServices.download_image.RequestAsync(card_url beatmapset_id) with
                    | Some image ->
                        let square = crop_to_square image
                        let clone = square.Clone()
                        ImageServices.save_image_jpg.Request((square, path), square.Dispose)
                        return Some clone
                    | None -> return None
            with err ->
                Logging.Debug "Could not load thumbnail for beatmapset %i: %O" beatmapset_id err
                return None
        }

module OsuApi =

    let private http =
        let handler = new HttpClientHandler()
        handler.AutomaticDecompression <- DecompressionMethods.Deflate ||| DecompressionMethods.GZip
        let client = new HttpClient(handler)
        client.DefaultRequestHeaders.Add("User-Agent", "Interlude")
        client.DefaultRequestHeaders.Add("Accept-Encoding", "gzip, deflate")
        client

    let mutable private credentials: OsuApiCredentials = OsuApiCredentials.Default
    let mutable private credentials_loaded = false
    let mutable private cached_token: (string * DateTime) option = None

    let credentials_value () : OsuApiCredentials =
        if not credentials_loaded then
            credentials <- OsuApiCredentials.Load()
            credentials_loaded <- true

        credentials

    let save_credentials (client_id: string, client_secret: string) : unit =
        credentials <- { ClientId = client_id.Trim(); ClientSecret = client_secret.Trim() }
        credentials_loaded <- true
        cached_token <- None
        credentials.Save()

    let is_configured () : bool =
        let c = credentials_value ()
        not (String.IsNullOrWhiteSpace c.ClientId) && not (String.IsNullOrWhiteSpace c.ClientSecret)

    let private request_token () : Async<string option> =
        async {
            let c = credentials_value ()

            if String.IsNullOrWhiteSpace c.ClientId || String.IsNullOrWhiteSpace c.ClientSecret then
                return None
            else

            try
                use body =
                    new FormUrlEncodedContent(
                        [ "client_id", c.ClientId; "client_secret", c.ClientSecret; "grant_type", "client_credentials"; "scope", "public" ]
                        |> dict
                    )

                let! response = http.PostAsync("https://osu.ppy.sh/oauth/token", body) |> Async.AwaitTask
                let! text = response.Content.ReadAsStringAsync() |> Async.AwaitTask

                if not response.IsSuccessStatusCode then
                    Logging.Warn "osu! api token request failed (%O): %s" response.StatusCode text
                    return None
                else
                    use doc = JsonDocument.Parse text
                    let root = doc.RootElement

                    match OsuJson.try_prop "access_token" root with
                    | Some access_token when access_token.ValueKind = JsonValueKind.String ->
                        let lifetime = max 60.0 (OsuJson.float_prop "expires_in" root - 60.0)
                        let value = access_token.GetString()
                        cached_token <- Some(value, DateTime.UtcNow.AddSeconds lifetime)
                        return Some value
                    | _ ->
                        Logging.Warn "osu! api token response had no access_token"
                        return None
            with err ->
                Logging.Warn "osu! api token error: %O" err
                return None
        }

    let private get_token () : Async<string option> =
        async {
            match cached_token with
            | Some (value, expiry) when DateTime.UtcNow < expiry -> return Some value
            | _ -> return! request_token ()
        }

    let private parse_details (json: string) : OsuBeatmapsetDetails option =
        try
            use doc = JsonDocument.Parse json
            let root = doc.RootElement

            let cover =
                match OsuJson.try_prop "covers" root with
                | Some covers ->
                    let large = OsuJson.string_prop "cover@2x" covers

                    if large = "" then
                        OsuJson.string_prop "cover" covers
                    else
                        large
                | None -> ""

            let description =
                match OsuJson.try_prop "description" root with
                | Some d ->
                    let bbcode = OsuJson.string_prop "bbcode" d

                    if bbcode = "" then
                        OsuJson.strip_bbcode (OsuJson.string_prop "description" d)
                    else
                        OsuJson.strip_bbcode bbcode
                | None -> ""

            let named (name: string) : string =
                match OsuJson.try_prop name root with
                | Some element ->
                    match OsuJson.string_prop "name" element with
                    // "unspecified" is osu!'s way of saying the mapper didn't pick one
                    | value when value = "Unspecified" || value = "Any" -> ""
                    | value -> value
                | None -> ""

            let packs =
                match OsuJson.try_prop "pack_tags" root with
                | Some pack_tags when pack_tags.ValueKind = JsonValueKind.Array ->
                    pack_tags.EnumerateArray()
                    |> Seq.choose (fun element ->
                        if element.ValueKind <> JsonValueKind.String then
                            None
                        else
                            match element.GetString() with
                            | null -> None
                            | name -> Some name
                    )
                    |> Array.ofSeq
                | _ -> [||]

            let nominators =
                let related_users =
                    match OsuJson.try_prop "related_users" root with
                    | Some users when users.ValueKind = JsonValueKind.Array ->
                        users.EnumerateArray()
                        |> Seq.map(fun user -> OsuJson.int_prop "id" user, OsuJson.string_prop "username" user)
                        |> Seq.filter(fun (_, username) -> username <> "")
                        |> Map.ofSeq
                    | _ -> Map.empty

                match OsuJson.try_prop "current_nominations" root with
                | Some nominations when nominations.ValueKind = JsonValueKind.Array ->
                    nominations.EnumerateArray()
                    |> Seq.choose(fun nomination ->
                        let was_reset =
                            match OsuJson.try_prop "reset" nomination with
                            | Some reset -> reset.ValueKind = JsonValueKind.True
                            | None -> false

                        if was_reset then
                            None
                        else
                            let user_id = OsuJson.int_prop "user_id" nomination

                            match Map.tryFind user_id related_users with
                            | Some username -> Some username
                            | None -> if user_id > 0 then Some(sprintf "user %i" user_id) else None
                    )
                    |> Array.ofSeq
                | _ -> [||]

            Some
                {
                    CoverUrl = cover
                    Bpm = OsuJson.float_prop "bpm" root
                    Description = description
                    CommentsCount = OsuJson.int_prop "comments_count" root
                    Tags = OsuJson.string_prop "tags" root
                    Source = OsuJson.string_prop "source" root
                    Genre = named "genre"
                    Language = named "language"
                    Packs = packs
                    Nominators = nominators
                    RankedDate = OsuJson.string_prop "ranked_date" root
                    SubmittedDate = OsuJson.string_prop "submitted_date" root
                    Rating = OsuJson.float_prop "rating" root
                }
        with err ->
            Logging.Warn "Could not parse osu! beatmapset details: %O" err
            None

    /// The mirror rate limits aggressively, so give it a few chances before giving up
    let private request_details (url: string) : Async<string option> =
        async {
            let mutable attempt = 0
            let mutable result = None

            while result.IsNone && attempt < 3 do
                attempt <- attempt + 1

                try
                    let! response = http.GetAsync url |> Async.AwaitTask

                    if response.StatusCode = Net.HttpStatusCode.TooManyRequests then
                        Logging.Info "Mirror is rate limiting, retrying details for %s" url
                        do! Async.Sleep 3000
                    elif response.IsSuccessStatusCode then
                        let! text = response.Content.ReadAsStringAsync() |> Async.AwaitTask

                        if text.Trim() = "" then
                            Logging.Warn "Details request for %s came back empty" url
                            attempt <- 3
                        else
                            result <- Some text
                    else
                        Logging.Warn "Details request for %s returned %O" url response.StatusCode
                        attempt <- 3
                with err ->
                    Logging.Warn "Details request for %s failed: %O" url err
                    attempt <- 3

            return result
        }

    let private mirror_details_json (beatmapset_id: int) : Async<string option> =
        async {
            // the mirror's own set route is the one that reliably answers, the osu!-shaped one is a bonus
            let! mirrored = request_details (sprintf "https://catboy.best/api/v2/s/%i" beatmapset_id)

            match mirrored with
            | Some json -> return Some json
            | None -> return! request_details (sprintf "https://catboy.best/api/v2/beatmapsets/%i" beatmapset_id)
        }

    /// Fallback that needs the oauth client, used when the mirror won't answer
    let private official_details_json (beatmapset_id: int) : Async<string option> =
        async {
            if not (is_configured ()) then
                return None
            else
                let! token_result = get_token ()

                match token_result with
                | None -> return None
                | Some bearer ->
                    try
                        use request =
                            new HttpRequestMessage(
                                HttpMethod.Get,
                                sprintf "https://osu.ppy.sh/api/v2/beatmapsets/%i" beatmapset_id
                            )

                        request.Headers.Authorization <- AuthenticationHeaderValue("Bearer", bearer)
                        let! response = http.SendAsync request |> Async.AwaitTask

                        if not response.IsSuccessStatusCode then
                            Logging.Warn "osu! api details returned %O" response.StatusCode
                            return None
                        else
                            let! text = response.Content.ReadAsStringAsync() |> Async.AwaitTask
                            return Some text
                    with err ->
                        Logging.Warn "osu! api details error: %O" err
                        return None
        }

    /// Cover art, description, tags and comment count for a beatmapset, no login needed
    let fetch_details (beatmapset_id: int) : Async<OsuBeatmapsetDetails option> =
        async {
            let! mirror = mirror_details_json beatmapset_id

            match mirror with
            | Some text -> return parse_details text
            | None ->
                let! official = official_details_json beatmapset_id

                match official with
                | Some text -> return parse_details text
                | None -> return None
        }

    /// The raw .osu file for one difficulty, so charts can be rated before installing them
    let fetch_beatmap_file (beatmap_id: int) : Async<string option> =
        async {
            try
                let! response =
                    http.GetAsync(sprintf "https://catboy.best/osu/%i" beatmap_id) |> Async.AwaitTask

                if not response.IsSuccessStatusCode then
                    Logging.Warn "osu! file request for %i returned %O" beatmap_id response.StatusCode
                    return None
                else
                    let! text = response.Content.ReadAsStringAsync() |> Async.AwaitTask
                    return Some text
            with err ->
                Logging.Warn "osu! file request for %i failed: %O" beatmap_id err
                return None
        }

    let private parse_comments (json: string) : OsuComment array =
        try
            use doc = JsonDocument.Parse json

            match OsuJson.try_prop "comments" doc.RootElement with
            | Some comments when comments.ValueKind = JsonValueKind.Array ->
                comments.EnumerateArray()
                |> Seq.map(fun comment ->

                    let username =
                        match OsuJson.try_prop "user" comment with
                        | Some user -> OsuJson.string_prop "username" user
                        | None -> ""

                    {
                        Username = username
                        Message = OsuJson.string_prop "message" comment
                        Votes = OsuJson.int_prop "votes_count" comment
                        Replies = OsuJson.int_prop "replies_count" comment
                    }
                )
                |> Array.ofSeq
            | _ -> [||]
        with err ->
            Logging.Warn "Could not parse osu! comments: %O" err
            [||]

    /// Comments on a beatmapset, requires the oauth client credentials to be set up.
    /// None means "couldn't fetch" (not configured, or the request failed)
    let fetch_comments (beatmapset_id: int) : Async<OsuComment array option> =
        async {
            match! get_token () with
            | None -> return None
            | Some bearer ->
                try
                    use request =
                        new HttpRequestMessage(
                            HttpMethod.Get,
                            sprintf
                                "https://osu.ppy.sh/api/v2/comments?commentable_type=beatmapset&commentable_id=%i&sort=newest"
                                beatmapset_id
                        )

                    request.Headers.Authorization <- AuthenticationHeaderValue("Bearer", bearer)
                    let! response = http.SendAsync request |> Async.AwaitTask
                    let! text = response.Content.ReadAsStringAsync() |> Async.AwaitTask

                    if not response.IsSuccessStatusCode then
                        Logging.Warn "osu! comments request failed (%O)" response.StatusCode
                        return None
                    else
                        return Some(parse_comments text)
                with err ->
                    Logging.Warn "osu! comments error: %O" err
                    return None
        }
