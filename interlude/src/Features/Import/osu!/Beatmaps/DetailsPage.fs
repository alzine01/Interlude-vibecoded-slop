namespace Interlude.Features.Import.Osu

open System
open System.IO
open Percyqaz.Common
open Percyqaz.Flux.Audio
open Percyqaz.Flux.Graphics
open Percyqaz.Flux.Input
open Percyqaz.Flux.Windowing
open Percyqaz.Flux.UI
open Percyqaz.Data
open Prelude
open Prelude.Data
open Interlude.UI
open Interlude.Features.Import

/// Interlude's own star rating + MinaCalc MSD for a difficulty, without installing it
type private PreviewRating =
    {
        InterludeRating: float32
        Msd: float32 option
        /// Estimated dan, formatted like the level select shows it - with the colour of that dan
        Dan: (string * Prelude.Calculator.Dan.DanColors.GlyphGradient) option
        /// Detected charting patterns, e.g. "tech, jacks"
        Patterns: string
        Bpm: float
        Tags: string
        Source: string
    }

module private Preview =

    let private folder = Path.Combine(Path.GetTempPath(), "Interlude-osu-preview")

    /// Rates a single difficulty from the text of its .osu file
    let rate (beatmap_id: int) (osu_file: string) : PreviewRating option =
        try
            Directory.CreateDirectory folder |> ignore
            let path = Path.Combine(folder, sprintf "%i.osu" beatmap_id)
            File.WriteAllText(path, osu_file)

            match Prelude.Formats.Osu.Beatmap.TryReadFromFile path with
            | Error reason ->
                Logging.Debug "Could not parse preview .osu %i: %s" beatmap_id reason
                None
            | Ok beatmap ->
                let options: Prelude.Formats.Conversions.ConversionOptions =
                    {
                        AssetMode = Prelude.Formats.Conversions.AssetMode.Copy
                        EtternaPackName = None
                        ChangedAfter = None
                        PackName = "preview"
                    }

                let context: Prelude.Formats.Conversions.ConversionContext =
                    { Options = options; OriginalPath = path }

                match Prelude.Formats.Conversions.OsuConverter.convert beatmap context with
                | Error skipped ->
                    Logging.Debug "Could not convert preview .osu %i: %O" beatmap_id skipped
                    None
                | Ok chart ->
                    let notes = chart.Chart.ToNoteData()
                    let rating = Prelude.Calculator.Difficulty.calculate(1.0f<rate>, notes)

                    let msd =
                        Interlude.Features.LevelSelect.MinaCalcRating.calculate_overall_msd 1.0f<rate> notes

                    let bpm =
                        match TimeArray.first chart.Chart.BPM with
                        | Some first -> float (MS_PER_MINUTE / first.Data.MsPerBeat)
                        | None -> 0.0

                    // the dan calculator in this fork estimates the course dan, and the feature extractor
                    // describes how the chart is written (jacks, chords, density)
                    let dan =
                        try
                            let od = max 0.0 beatmap.Difficulty.OverallDifficulty

                            match Prelude.Calculator.Dan.DanCalc.analyze(1.0f<rate>, notes, bpm, od) with
                            | Some result ->
                                Some(
                                    Prelude.Calculator.Dan.Format.format result,
                                    Prelude.Calculator.Dan.DanColors.glyph_gradient result.Tier
                                )
                            | None -> None
                        with err ->
                            Logging.Debug "Could not estimate the dan of %i: %O" beatmap_id err
                            None

                    let patterns =
                        try
                            let features =
                                Prelude.Calculator.Dan.Features.extract(1.0f<rate>, notes, bpm)

                            let chords = features.JumpRatio + features.HandRatio + features.QuadRatio

                            [|
                                if features.JackRatio > 0.15 then
                                    yield "jacks"

                                if chords > 0.45 then
                                    yield "handstream"
                                elif chords > 0.25 then
                                    yield "jumps"

                                if features.StreamPurity > 0.7 && chords <= 0.25 then
                                    yield "stream"

                                if features.NpsP90 > 9.0 then
                                    yield "dense"
                            |]
                            |> String.concat ", "
                        with err ->
                            Logging.Debug "Could not analyse the patterns of %i: %O" beatmap_id err
                            ""

                    Some
                        {
                            InterludeRating = rating.Overall
                            Msd = msd
                            Dan = dan
                            Patterns = patterns
                            Bpm = bpm
                            Tags = chart.Header.Tags |> String.concat " "
                            Source = defaultArg chart.Header.Source ""
                        }
        with err ->
            Logging.Debug "Could not rate preview .osu %i: %O" beatmap_id err
            None

/// Lets you paste an osu! oauth client id + secret so comments can be read in-game
type OsuApiSetupPage() =
    inherit Page()

    let client_id = Setting.simple(OsuApi.credentials_value().ClientId)
    let client_secret = Setting.simple(OsuApi.credentials_value().ClientSecret)
    let mutable saved = false

    override this.Content() : Widget =
        let instructions =
            TextWrap.lines 18.0f 900.0f %"beatmap_browser.api.instructions" |> List.truncate 5

        let instruction_widgets : Widget list =
            [
                for i, instruction in List.indexed instructions do
                    let widget : Widget =
                        Text(instruction)
                            .Align(Alignment.LEFT)
                            .Color(Colors.grey_1)
                            .Position(
                                page_position(i, 1, PageWidth.Full)
                                    .ShrinkL(PAGE_LABEL_WIDTH)
                                    .ShrinkY(Style.PADDING)
                            )

                    yield widget
            ]

        let saved_widget : Widget =
            Text(%"beatmap_browser.api.saved")
                .Align(Alignment.LEFT)
                .Color(Colors.green_accent)
                .Position(page_position(13, 1, PageWidth.Full).ShrinkL(PAGE_LABEL_WIDTH))
                .Conditional(fun () -> saved)

        let client_id_widget : Widget = PageTextEntry(%"beatmap_browser.api.client_id", client_id).Pos(7)

        let client_secret_widget : Widget =
            PageTextEntry(%"beatmap_browser.api.client_secret", client_secret).Pos(9)

        let save_widget : Widget =
            PageButton(
                %"beatmap_browser.api.save",
                fun () ->
                    OsuApi.save_credentials (client_id.Value, client_secret.Value)
                    saved <- true
            )
                .Pos(11)

        page_container()
            .With(
                [ client_id_widget; client_secret_widget; save_widget ]
                @ instruction_widgets
                @ [ saved_widget ]
            )

    override this.Title = %"beatmap_browser.api"

type private CommentsState =
    | LoadingComments
    | LoadedComments
    | UnavailableComments

type private BeatmapDetailsView(data: MinoBeatmapSet) =
    inherit NavigationContainer.Base()

    let hero_height = 280.0f

    let beatmaps =
        data.beatmaps
        |> Array.filter(fun bm -> bm.mode = "mania")
        |> Array.sortBy(fun bm -> bm.difficulty_rating)

    let mutable details: OsuBeatmapsetDetails option = None
    let mutable comments_state = LoadingComments
    let mutable comments: OsuComment array = [||]
    let mutable cover: Sprite option = None
    let cover_fade = Animation.Fade(0.0f)
    let mutable download_status = BeatmapDownloadStatus.NotDownloaded
    let mutable download_progress = 0.0f
    let mutable download_task: TrackedTask option = None
    let mutable preview_ratings: Map<int, PreviewRating> = Map.empty
    let mutable unloaded = false

    // the description scrolls, so its layout is cached instead of measured every frame
    let mutable description_items: (string * bool) list = [] // text, and whether it is an image
    let mutable description_layout: (string * bool * float32 * float32) list = [] // text, is an image, width, height
    let mutable description_width = -1.0f
    let mutable description_images_loaded = -1
    let mutable description_scroll = 0.0f
    let mutable description_max_scroll = 0.0f
    let mutable description_region = Rect.FromSize(0.0f, 0.0f, 0.0f, 0.0f)
    let mutable description_links: (Rect * string) list = []
    let description_images = System.Collections.Generic.Dictionary<string, Sprite>()
    let description_requested = System.Collections.Generic.HashSet<string>()

    // the 30 second mp3 preview of the song, so a beatmap can be listened to before downloading it
    let mutable preview_sound: SoundEffect option = None
    let mutable preview_loading = false
    let mutable preview_playing = false
    let mutable difficulties_scroll = 0
    let mutable difficulties_max_scroll = 0
    let mutable difficulties_region = Rect.FromSize(0.0f, 0.0f, 0.0f, 0.0f)

    // the same badge the search results use, so a map looks the same wherever you meet it
    let status_text, status_fill, status_color = BeatmapStatusBadge.of_status data.status

    let keymodes_string =
        let modes =
            beatmaps
            |> Seq.map(fun bm -> int bm.cs)
            |> Seq.filter(fun k -> k >= 3 && k <= 10)
            |> Seq.distinct
            |> Seq.sort
            |> Array.ofSeq

        if modes.Length = 0 then ""
        elif modes.Length > 3 then sprintf "%i-%iK" modes.[0] modes.[modes.Length - 1]
        else modes |> Seq.map(sprintf "%iK") |> String.concat ", "

    let preview_label () =
        if preview_loading then
            sprintf "%s %s" Icons.REFRESH_CW %"beatmap_browser.details.preview_loading"
        elif preview_playing then
            sprintf "%s %s" Icons.SQUARE %"beatmap_browser.details.preview_stop"
        else
            sprintf "%s %s" Icons.PLAY %"beatmap_browser.details.preview"

    /// The preview mixes straight into whatever is playing otherwise, so the music is muted while it
    /// runs and comes back afterwards
    let set_preview_playing (playing: bool) : unit =
        preview_playing <- playing
        Audio.set_music_muted playing

    let download_label () =
        match download_status with
        | BeatmapDownloadStatus.NotDownloaded -> Icons.DOWNLOAD + " " + %"beatmap_browser.details.download"
        | BeatmapDownloadStatus.Downloading ->
            sprintf "%s %s %i%%" Icons.X %"beatmap_browser.details.cancel" (int (download_progress * 100.0f))
        | BeatmapDownloadStatus.Installed -> Icons.CHECK + " " + %"beatmap_browser.details.installed"
        | BeatmapDownloadStatus.DownloadFailed -> Icons.X + " " + %"beatmap_browser.details.download_failed"

    override this.Navigate() : unit =
        if this.CanPrevious() && (%%"left").Pressed() then
            this.Previous()

        if this.CanNext() && (%%"right").Pressed() then
            this.Next()

        if (%%"select").Pressed() then
            this.SelectFocusedChild()

    member private this.LoadCover() : unit =
        async {
            let! bmp = OsuImages.get_cover data.id

            match bmp with
            | Some bmp ->
                GameThread.defer(fun () ->
                    cover <-
                        Some(
                            Sprite.upload_one
                                false
                                LinearSampling
                                (SpriteUpload.OfImage("OSU_BEATMAP_COVER", bmp))
                        )

                    cover_fade.Target <- 1.0f
                )
            | None -> ()
        }
        |> Async.Start

    /// Plays the short preview of the song, or stops it when it's already playing
    member private this.Preview() : unit =
        match preview_sound with
        | Some sound when preview_playing ->
            sound.Stop()
            set_preview_playing false
        | Some sound ->
            sound.Play(0.4)
            set_preview_playing true
        | None ->
            if not preview_loading then
                preview_loading <- true

                async {
                    let! stream = OsuApi.fetch_preview data.id

                    GameThread.defer(fun () ->
                        preview_loading <- false

                        match stream with
                        | Some stream ->
                            if unloaded then
                                stream.Dispose()
                            else
                                try
                                    let sound = SoundEffect.FromStream(sprintf "OSU_PREVIEW_%i" data.id, stream)
                                    sound.Play(0.4)
                                    preview_sound <- Some sound
                                    set_preview_playing true
                                with err ->
                                    Logging.Warn "Could not play the osu! preview: %O" err
                        | None -> ()
                    )
                }
                |> Async.Start

    /// The cover and any images in the description are full size textures, released when the page closes
    member this.Unload() : unit =
        unloaded <- true

        match cover with
        | Some sprite ->
            Sprite.destroy sprite |> ignore
            cover <- None
        | None -> ()

        for image in description_images.Values do
            Sprite.destroy image |> ignore

        description_images.Clear()

        match preview_sound with
        | Some sound ->
            sound.Stop()
            sound.Free()
            preview_sound <- None
        | None -> ()

        set_preview_playing false

    /// Downloads an image from a description once, and uploads it when it arrives
    member private this.RequestImage(url: string) : unit =
        if description_requested.Add url then
            async {
                let! bitmap = WebServices.download_image.RequestAsync url

                match bitmap with
                | Some bitmap ->
                    GameThread.defer(fun () ->
                        if unloaded then
                            bitmap.Dispose()
                        else
                            description_images.[url] <-
                                Sprite.upload_one
                                    false
                                    LinearSampling
                                    (SpriteUpload.OfImage(sprintf "OSU_DESC_IMAGE_%i" (hash url), bitmap))
                    )
                | None -> ()
            }
            |> Async.Start

    member private this.LoadDetails() : unit =
        async {
            let! result = OsuApi.fetch_details data.id

            GameThread.defer(fun () ->
                details <- result

                description_items <-
                    match result with
                    | Some d when d.Description <> "" ->
                        d.Description.Split('\n')
                        |> Array.map(fun line ->
                            if line.Length > 0 && line.[0] = OsuDescriptionText.image_marker then
                                line.Substring 1, true
                            else
                                line, false
                        )
                        |> List.ofArray
                    | _ -> []

                description_width <- -1.0f
            )
        }
        |> Async.Start

    member private this.LoadComments() : unit =
        comments_state <- LoadingComments

        async {
            let! result = OsuApi.fetch_comments data.id

            match result with
            | Some c ->
                GameThread.defer(fun () ->
                    comments <- c
                    comments_state <- LoadedComments
                )
            | None -> GameThread.defer(fun () -> comments_state <- UnavailableComments)
        }
        |> Async.Start

    /// Downloads the .osu files one at a time and rates them with Interlude + MinaCalc
    member private this.LoadRatings() : unit =
        async {
            for bm in beatmaps |> Array.truncate 16 do
                if not unloaded then
                    let! osu_file = OsuApi.fetch_beatmap_file bm.id

                    match osu_file with
                    | Some osu_file ->
                        match Preview.rate bm.id osu_file with
                        | Some rating ->
                            GameThread.defer(fun () -> preview_ratings <- Map.add bm.id rating preview_ratings)
                        | None -> ()
                    | None -> ()
        }
        |> Async.Start

    /// Starts the download, or stops it if it's already running
    member private this.Download() : unit =
        if download_status = BeatmapDownloadStatus.Downloading then
            match download_task with
            | Some task -> task.Cancel()
            | None -> ()
        elif
            download_status = BeatmapDownloadStatus.NotDownloaded
            || download_status = BeatmapDownloadStatus.DownloadFailed
        then
            download_task <-
                Some(
                    BeatmapDownload.start
                        data
                        (fun s -> GameThread.defer(fun () -> download_status <- s))
                        (fun p -> GameThread.defer(fun () -> download_progress <- p))
                )

    override this.Init(parent: Widget) : unit =
        this.LoadCover()
        this.LoadDetails()
        this.LoadComments()
        this.LoadRatings()

        this.Add(
            AngledButton(
                download_label,
                (fun () -> this.Download()),
                (fun () ->
                    if download_status = BeatmapDownloadStatus.Downloading then
                        Colors.red_accent.O3
                    else
                        Colors.cyan.O3
                )
            )
                .Position(Position.SliceB(60.0f).SliceL(0.0f, 300.0f)),
            AngledButton(
                %"beatmap_browser.details.open",
                (fun () -> open_url (sprintf "https://osu.ppy.sh/beatmapsets/%i" data.id)),
                (fun () -> Colors.pink.O3)
            )
                .Position(Position.SliceB(60.0f).SliceL(310.0f, 300.0f)),
            AngledButton(preview_label, (fun () -> this.Preview()), (fun () -> Colors.yellow_accent.O3))
                .Position(Position.SliceB(60.0f).SliceL(620.0f, 260.0f)),
            AngledButton(
                %"beatmap_browser.details.setup_api",
                (fun () -> OsuApiSetupPage().Show()),
                (fun () -> Colors.grey_2.O3)
            )
                .Position(Position.SliceB(60.0f).SliceR(300.0f))
        )

        base.Init(parent)

    override this.Update(elapsed_ms: float, moved: bool) : unit =
        cover_fade.Update elapsed_ms

        if difficulties_max_scroll > 0 && difficulties_region.Height > 0.0f && Mouse.hover difficulties_region then
            let delta = int (Math.Round(float (Mouse.scroll())))

            if delta <> 0 then
                difficulties_scroll <- max 0 (min difficulties_max_scroll (difficulties_scroll - delta))

        // the description is scrolled in pixels because it can contain images
        if description_max_scroll > 0.0f && description_region.Height > 0.0f && Mouse.hover description_region then
            let delta = Mouse.scroll()

            if delta <> 0.0f then
                description_scroll <- max 0.0f (min description_max_scroll (description_scroll - delta * 60.0f))

        // the preview button goes back to normal when the sound has finished by itself
        if preview_playing then
            match preview_sound with
            | Some sound when not sound.IsPlaying -> set_preview_playing false
            | _ -> ()

        // a link in the description opens in the browser
        match description_links |> List.tryFind(fun (rect, _) -> rect.Contains(Mouse.x(), Mouse.y())) with
        | Some (_, url) when Mouse.left_clicked () -> open_url url
        | _ -> ()

        base.Update(elapsed_ms, moved)

    override this.Draw() : unit =
        let bounds = this.Bounds

        Render.rect bounds Colors.shadow_2.O2

        // ------------------------------------------------ banner
        let hero = bounds.SliceT(hero_height)
        Render.rect hero Colors.shadow_1.O3

        match cover with
        | Some sprite -> Render.sprite hero (Color.White.O4a(cover_fade.Alpha)) sprite
        | None -> ()

        // only darken enough to keep the text readable - the art should still show through
        Render.rect hero (Color.Black.O4a 60)
        Render.rect (hero.SliceB(110.0f)) (Color.Black.O4a 90)

        let hero_inner = hero.Shrink(40.0f, 0.0f).ShrinkY(26.0f)
        let subtitle_rect = hero_inner.SliceB(28.0f)
        let title_rect = hero_inner.ShrinkB(28.0f).SliceB(62.0f)

        Text.fill(Style.font, data.title, title_rect, Colors.white, Alignment.LEFT)

        Text.fill(
            Style.font,
            sprintf "%s  •  %s" data.artist data.creator,
            subtitle_rect,
            Colors.grey_1,
            Alignment.LEFT
        )

        Render.rect (hero.SliceB(3.0f)) status_color.O3

        let badge = Rect.FromSize(hero.Right - 250.0f, hero.Top + 26.0f, 200.0f, 42.0f)
        Render.rect badge status_fill.O1
        CardChrome.outline badge 1.0f status_color.O3
        Text.fill(Style.font, status_text, badge.Shrink(10.0f, 8.0f), status_color, Alignment.CENTER)

        // ------------------------------------------------ body
        let body = bounds.ShrinkT(hero_height).ShrinkB(100.0f).Shrink(40.0f, 26.0f)

        let text_width = body.Width * 0.52f
        let comments_left = body.Left + body.Width * 0.58f
        let comments_width = body.Width * 0.40f

        /// Lays out little labelled chips, wrapping as needed. Returns the y below them
        let chips (start_x: float32) (width: float32) (start_y: float32) (items: string array) : float32 =
            let scale = 15.0f
            let mutable tx = start_x
            let mutable ty = start_y

            for item in items |> Array.truncate 12 do
                let text = if item.Length > 22 then item.Substring(0, 22) else item
                let w = Text.measure(Style.font, text) * scale + 18.0f

                if tx + w > start_x + width then
                    tx <- start_x
                    ty <- ty + 32.0f

                if ty + 28.0f <= body.Bottom then
                    Render.rect (Rect.FromSize(tx, ty, w, 26.0f)) Colors.shadow_1.O3

                    Text.draw_aligned(
                        Style.font,
                        text,
                        scale,
                        tx + 9.0f,
                        ty + 3.0f,
                        Colors.grey_1,
                        Alignment.LEFT
                    )

                tx <- tx + w + 6.0f

            ty + 34.0f

        let bpm, comment_count =
            match details with
            | Some d -> d.Bpm, d.CommentsCount
            | None -> 0.0, 0

        // fall back on what the .osu files tell us when the api doesn't answer
        let bpm =
            if bpm > 0.0 then
                bpm
            else
                preview_ratings
                |> Map.tryPick (fun _ r -> if r.Bpm > 0.0 then Some r.Bpm else None)
                |> Option.defaultValue 0.0

        let tags_text =
            match details with
            | Some d when d.Tags <> "" -> d.Tags
            | _ ->
                preview_ratings
                |> Map.tryPick (fun _ r -> if r.Tags <> "" then Some r.Tags else None)
                |> Option.defaultValue ""

        let source_text =
            match details with
            | Some d when d.Source <> "" -> d.Source
            | _ ->
                preview_ratings
                |> Map.tryPick (fun _ r -> if r.Source <> "" then Some r.Source else None)
                |> Option.defaultValue ""

        // ------------------------------------------------ left column
        let mutable y = body.Top

        let line (text: string) (scale: float32) (color: Color) (height: float32) : unit =
            Text.draw_aligned(Style.font, text, scale, body.Left, y, color, Alignment.LEFT)
            y <- y + height

        let header (text: string) : unit =
            y <- y + 10.0f
            line text 18.0f status_color 26.0f
            y <- y + 4.0f

        let stats =
            [
                if keymodes_string <> "" then yield keymodes_string
                if bpm > 0.0 then yield sprintf "%.0f BPM" bpm
                yield sprintf "%s %s" Icons.PLAY (data.play_count.ToString("N0"))
                yield sprintf "%s %s" Icons.HEART (data.favourite_count.ToString("N0"))
                yield sprintf "%s %i" Icons.MESSAGE_CIRCLE comment_count
            ]
            |> String.concat "     "

        line stats 18.0f Colors.grey_1 30.0f

        let scrollbar (region: Rect) (offset: int) (total: int) (visible: int) : unit =
            if total > visible && region.Height > 0.0f then
                let track = Rect.FromSize(region.Right - 5.0f, region.Top, 4.0f, region.Height)
                Render.rect track Colors.shadow_1.O3

                let thumb_height = max 24.0f (region.Height * float32 visible / float32 total)
                let progress = float32 offset / float32 (total - visible)

                Render.rect
                    (Rect.FromSize(
                        track.Left,
                        region.Top + (region.Height - thumb_height) * progress,
                        4.0f,
                        thumb_height
                    ))
                    Colors.grey_2.O3

        /// The engine has no scissor rectangle, so a pane's contents are masked with the stencil buffer
        let clipped (region: Rect) (draw: unit -> unit) : unit =
            if region.Width > 0.0f && region.Height > 0.0f then
                Render.stencil_create false
                Render.rect region Color.Transparent
                Render.stencil_begin_draw()
                draw ()
                Render.stencil_finish()

        let row_height = 30.0f
        let line_height = 24.0f

        // the rating columns are measured and pulled in from the edge, so scrollbars and long names never sit on top of them
        let il_width = Text.measure(Style.font, "IL 00.00") * 17.0f
        let msd_width = Text.measure(Style.font, "MSD 00.0") * 17.0f
        let dan_width = Text.measure(Style.font, "10++") * 17.0f
        let pattern_width = Text.measure(Style.font, "jacks, handstream, dense") * 15.0f

        let msd_column = body.Left + text_width - 14.0f
        let rating_column = msd_column - msd_width - 12.0f
        let dan_column = rating_column - il_width - 12.0f
        let pattern_column = dan_column - dan_width - 12.0f
        let name_column = body.Left + 90.0f

        let name_width =
            max 60.0f (pattern_column - pattern_width - 12.0f - name_column)


        // lay the description out up front so the two halves of the column can be sized to what they hold
        let wrap_width = text_width - 12.0f

        for url, is_image in description_items do
            if is_image && not (description_images.ContainsKey url) then
                this.RequestImage url

        if description_width <> wrap_width || description_images_loaded <> description_images.Count then
            description_width <- wrap_width
            description_images_loaded <- description_images.Count

            description_layout <-
                description_items
                |> List.collect(fun (text, is_image) ->
                    if is_image then
                        let width, height =
                            match description_images.TryGetValue text with
                            | true, sprite ->
                                // images keep their natural size so small logos don't get blown up,
                                // but they never exceed the pane's width or a sane height
                                let aspect = float32 sprite.Height / float32 (max 1 sprite.Width)
                                let mutable width = min wrap_width (float32 sprite.Width)
                                let mutable height = width * aspect

                                if height > 420.0f then
                                    width <- width * (420.0f / height)
                                    height <- 420.0f

                                width, max 24.0f height
                            | _ -> wrap_width, 60.0f

                        [ (text, true, width, height) ]
                    else
                        TextWrap.lines 17.0f wrap_width text
                        |> List.map(fun line -> (line, false, 0.0f, line_height))
                )

        let header_height = 40.0f
        let headers = if description_layout.IsEmpty then 1.0f else 2.0f
        let available = max 60.0f (body.Bottom - y - header_height * headers)

        let wanted_difficulties = float32 beatmaps.Length * row_height
        let wanted_description = description_layout |> List.sumBy(fun (_, _, _, height) -> height)

        let difficulties_height =
            if description_layout.IsEmpty then
                available
            else
                let share =
                    if wanted_difficulties + wanted_description <= 0.0f then
                        0.5f
                    else
                        wanted_difficulties / (wanted_difficulties + wanted_description)

                // between 30% and 70% depending on what the two lists actually need
                let balanced = available * max 0.3f (min 0.7f share)
                min wanted_difficulties (max (available * 0.3f) balanced)

        let difficulties_height = max (min 60.0f available) (min available difficulties_height)

        let draw_difficulty (bm: MinoBeatmap) (row_top: float32) : unit =
            Text.fill(
                Style.font,
                sprintf "%s %.2f" Icons.STAR bm.difficulty_rating,
                Rect.FromSize(body.Left, row_top, 82.0f, 28.0f),
                Colors.grey_1,
                Alignment.LEFT
            )

            Text.draw_aligned(
                Style.font,
                TextWrap.truncate 17.0f name_width bm.version,
                17.0f,
                name_column,
                row_top + 2.0f,
                Colors.white,
                Alignment.LEFT
            )

            match Map.tryFind bm.id preview_ratings with
            | Some r ->
                // the estimated dan, in the same colour the level select uses for it
                match r.Dan with
                | Some (dan, glyph) ->
                    Text.draw_aligned_stops(
                        Style.font,
                        dan,
                        17.0f,
                        dan_column,
                        row_top + 2.0f,
                        glyph.Stops,
                        glyph.Direction,
                        glyph.Rim,
                        Alignment.RIGHT
                    )
                | None -> ()

                if r.Patterns <> "" then
                    Text.draw_aligned(
                        Style.font,
                        TextWrap.truncate 15.0f pattern_width r.Patterns,
                        15.0f,
                        pattern_column,
                        row_top + 4.0f,
                        Colors.grey_2,
                        Alignment.RIGHT
                    )

                Text.draw_aligned(
                    Style.font,
                    sprintf "IL %.2f" r.InterludeRating,
                    17.0f,
                    rating_column,
                    row_top + 2.0f,
                    Colors.green_accent,
                    Alignment.RIGHT
                )

                match r.Msd with
                | Some msd ->
                    Text.draw_aligned(
                        Style.font,
                        sprintf "MSD %.1f" msd,
                        17.0f,
                        msd_column,
                        row_top + 2.0f,
                        Colors.cyan_accent,
                        Alignment.RIGHT
                    )
                | None -> ()
            | None -> ()

        if beatmaps.Length > 1 then
            header (sprintf "%s (%i)" %"beatmap_browser.details.difficulties" beatmaps.Length)
        else
            header (%"beatmap_browser.details.difficulties")

        let difficulties_area = Rect.FromSize(body.Left, y, text_width, difficulties_height)
        let visible_rows = max 1 (int (difficulties_area.Height / row_height))

        difficulties_region <- difficulties_area
        difficulties_max_scroll <- max 0 (beatmaps.Length - visible_rows)
        difficulties_scroll <- max 0 (min difficulties_scroll difficulties_max_scroll)

        let mutable row_top = difficulties_area.Top

        clipped difficulties_area (fun () ->
            for bm in beatmaps |> Array.skip difficulties_scroll |> Array.truncate visible_rows do
                draw_difficulty bm row_top
                row_top <- row_top + row_height
        )

        scrollbar difficulties_area difficulties_scroll beatmaps.Length visible_rows

        y <- difficulties_area.Bottom

        if not description_layout.IsEmpty then
            header (%"beatmap_browser.details.description")

            let description_area =
                Rect.FromSize(body.Left, y, text_width, max 0.0f (body.Bottom - y))

            let content_height = description_layout |> List.sumBy(fun (_, _, _, height) -> height)

            description_region <- description_area
            description_max_scroll <- max 0.0f (content_height - description_area.Height)
            description_scroll <- max 0.0f (min description_scroll description_max_scroll)
            description_links <- []

            let mutable item_top = description_area.Top - description_scroll

            clipped description_area (fun () ->
                for (text, is_image, width, height) in description_layout do
                    // only what can be seen is drawn, the stencil mask handles the partial rows
                    if item_top + height > description_area.Top && item_top < description_area.Bottom then
                        if is_image then
                            let rect = Rect.FromSize(description_area.Left, item_top, width, height)

                            match description_images.TryGetValue text with
                            | true, sprite -> Render.sprite rect Color.White sprite
                            | _ -> Render.rect rect Colors.shadow_1.O3
                        else
                            let mutable x = description_area.Left

                            for (segment, is_link) in TextWrap.link_segments text do
                                let width = Text.measure(Style.font, segment) * 17.0f

                                if width > 0.0f then
                                    Text.draw_aligned(
                                        Style.font,
                                        segment,
                                        17.0f,
                                        x,
                                        item_top,
                                        (if is_link then Colors.cyan_accent else Colors.white),
                                        Alignment.LEFT
                                    )

                                    if is_link then
                                        description_links <-
                                            (Rect.FromSize(x, item_top - 2.0f, width, 22.0f), segment) :: description_links

                                x <- x + width

                    item_top <- item_top + height
            )

            // images mean the pane has to be scrolled in pixels, not lines
            if description_max_scroll > 0.0f then
                let track =
                    Rect.FromSize(description_area.Right - 5.0f, description_area.Top, 4.0f, description_area.Height)

                Render.rect track Colors.shadow_1.O3

                let thumb_height = max 24.0f (description_area.Height * (description_area.Height / content_height))
                let progress = description_scroll / description_max_scroll

                Render.rect
                    (Rect.FromSize(
                        track.Left,
                        description_area.Top + (description_area.Height - thumb_height) * progress,
                        4.0f,
                        thumb_height
                    ))
                    Colors.grey_2.O3

            y <- description_area.Bottom

        // ------------------------------------------------ right column
        let mutable cy = body.Top
        let mutable comments_room = true

        let comment_line (text: string) (scale: float32) (color: Color) (height: float32) : unit =
            if comments_room && cy + height > body.Bottom then
                comments_room <- false

            if comments_room then
                Text.draw_aligned(Style.font, text, scale, comments_left, cy, color, Alignment.LEFT)
                cy <- cy + height

        Render.rect (Rect.FromSize(comments_left - 26.0f, body.Top, 1.0f, body.Height)) Colors.white.O1

        let comments_header =
            if comment_count > 0 then
                sprintf "%s (%i)" %"beatmap_browser.details.comments" comment_count
            else
                %"beatmap_browser.details.comments"

        comment_line comments_header 18.0f status_color 30.0f
        cy <- cy + 8.0f

        match comments_state with
        | LoadingComments -> comment_line (%"beatmap_browser.details.comments_loading") 17.0f Colors.grey_2 24.0f
        | UnavailableComments ->
            if OsuApi.is_configured() then
                comment_line (%"beatmap_browser.details.comments_unavailable") 17.0f Colors.grey_2 24.0f
            else
                for text in
                    TextWrap.lines 17.0f comments_width %"beatmap_browser.details.comments_need_api"
                    |> List.truncate 6 do
                    comment_line text 17.0f Colors.grey_2 24.0f
        | LoadedComments ->
            if comments.Length = 0 then
                comment_line (%"beatmap_browser.details.no_comments") 17.0f Colors.grey_2 24.0f
            else
                for comment in comments |> Array.truncate 3 do
                    comment_line
                        (sprintf "%s     %s %i" comment.Username Icons.HEART comment.Votes)
                        18.0f
                        Colors.white
                        26.0f

                    for text in
                        TextWrap.lines 17.0f (comments_width - 5.0f) comment.Message |> List.truncate 4 do
                        comment_line text 17.0f Colors.grey_1 23.0f

                    cy <- cy + 12.0f

        // ------------------------------------------------ map details
        cy <- cy + 16.0f
        comment_line (%"beatmap_browser.details.info") 18.0f status_color 30.0f
        cy <- cy + 4.0f

        if source_text <> "" then
            comment_line (%"beatmap_browser.details.source") 15.0f Colors.grey_2 24.0f

            for text in TextWrap.lines 16.0f comments_width source_text |> List.truncate 3 do
                comment_line text 16.0f Colors.grey_1 22.0f

        match details with
        | Some d ->
            let parts =
                [
                    if d.Genre <> "" then
                        yield sprintf "%s:  %s" %"beatmap_browser.details.genre" d.Genre

                    if d.Language <> "" then
                        yield sprintf "%s:  %s" %"beatmap_browser.details.language" d.Language
                ]

            if not parts.IsEmpty then
                comment_line (String.concat "        " parts) 16.0f Colors.grey_1 26.0f
        | None -> ()

        // "2026-01-28T13:24:01Z" -> "2026-01-28"
        let short_date (iso: string) : string =
            if iso.Length >= 10 then iso.Substring(0, 10) else iso

        match details with
        | Some d when d.Rating > 0.0 || d.RankedDate <> "" || d.SubmittedDate <> "" ->
            let parts =
                [
                    if d.Rating > 0.0 then
                        yield sprintf "%s:  %.1f / 10" %"beatmap_browser.details.rating" d.Rating

                    if d.RankedDate <> "" then
                        yield sprintf "%s:  %s" %"beatmap_browser.details.ranked" (short_date d.RankedDate)
                    elif d.SubmittedDate <> "" then
                        yield sprintf "%s:  %s" %"beatmap_browser.details.submitted" (short_date d.SubmittedDate)
                ]

            if not parts.IsEmpty then
                comment_line (String.concat "        " parts) 16.0f Colors.grey_1 26.0f
        | _ -> ()

        match details with
        | Some d when d.Nominators.Length > 0 ->
            comment_line (%"beatmap_browser.details.nominated_by") 15.0f Colors.grey_2 24.0f

            for text in TextWrap.lines 16.0f comments_width (String.concat ", " d.Nominators) |> List.truncate 2 do
                comment_line text 16.0f Colors.grey_1 22.0f
        | _ -> ()

        if tags_text <> "" then
            comment_line (%"beatmap_browser.details.tags") 15.0f Colors.grey_2 24.0f
            cy <- chips comments_left comments_width cy (tags_text.Split(' ', StringSplitOptions.RemoveEmptyEntries))

        match details with
        | Some d when d.Packs.Length > 0 ->
            comment_line (%"beatmap_browser.details.packs") 15.0f Colors.grey_2 24.0f
            cy <- chips comments_left comments_width cy d.Packs
        | _ -> ()

        base.Draw()

        // ------------------------------------------------ download progress
        if download_status = BeatmapDownloadStatus.Downloading then
            let bar = bounds.SliceB(6.0f)
            Render.rect bar Colors.shadow_2.O3
            Render.rect (bar.SliceL(bar.Width * download_progress)) status_color

type BeatmapDetailsPage(data: MinoBeatmapSet) =
    inherit Page()

    let view = BeatmapDetailsView(data)

    override this.Content() : Widget =
        (view :> Widget).Position(Position.Shrink(60.0f, 40.0f).ShrinkB(50.0f))

    override this.Init(parent: Widget) : unit =
        this.OnClose(fun () -> view.Unload())
        base.Init(parent)

    override this.Title = data.title
