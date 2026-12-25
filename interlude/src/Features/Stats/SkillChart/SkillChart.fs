namespace Interlude.Features.Stats

open System
open Percyqaz.Common
open Percyqaz.Flux.UI
open Percyqaz.Flux.Graphics
open Percyqaz.Flux.Input
open Prelude
open Prelude.Calculator
open Interlude.UI

/// A small flat button, in the same style as the rest of the stats cards
type private CardButton(label: string, onclick: unit -> unit) =
    inherit Button(label, onclick)

    override this.Draw() : unit =
        Render.rect this.Bounds (if this.Focused then !*Palette.MAIN_100 else !*Palette.DARKER)
        base.Draw()

/// Your overall rating, as one big number with an accent bar under it - the same shape as the level
/// card on the Overview tab, so the two read as part of the same page.
type private SkillChartRating() =
    inherit StaticWidget(NodeType.None)

    override this.Draw() : unit =
        Render.rect this.Bounds Colors.shadow_2.O2

        let state = SkillChartView.current ()
        let overall = state |> Option.map (fun s -> s.Overall) |> Option.defaultValue 0.0f
        let bounds = this.Bounds
        let left = bounds.Left + 20.0f
        let width = bounds.Width - 40.0f

        let line (y: float32) (text: string) : unit =
            Text.fill_b(Style.font, text, Rect.FromSize(left, bounds.Top + y, width, 26.0f), Colors.text_greyout, Alignment.LEFT)

        let stat (y: float32) (text: string) : unit =
            Text.fill_b(
                Style.font,
                text,
                Rect.FromSize(left, bounds.Top + y, width, 34.0f),
                Colors.text_subheading,
                Alignment.RIGHT
            )

        line 12.0f %"stats.skillchart.overall"

        // Every MSD/SSR number here is coloured with Etterna's MSD colouring, not with Interlude's
        // difficulty colouring, so the two scales never look alike
        let overall_accent =
            if overall > 0.0f then Difficulty.msd_color overall else Colors.white

        Text.fill_b(
            Style.font,
            sprintf "%.2f" overall,
            Rect.FromSize(left, bounds.Top + 34.0f, width, 86.0f),
            (overall_accent, Colors.shadow_2),
            Alignment.LEFT
        )

        line 120.0f (SkillChartView.current_name())

        match state with
        | Some s ->
            stat 24.0f (sprintf "%i %s" s.Charts (%"stats.skillchart.charts"))
            stat 62.0f (sprintf "%i %s" s.Scores (%"stats.skillchart.scores"))
        | None ->
            stat 24.0f "--"
            stat 62.0f "--"

        let strongest =
            match state with
            | Some s when s.Scores > 0 ->
                Array.zip PlayerRating.SKILLSETS s.Skillsets
                |> Array.sortByDescending snd
                |> Array.tryHead
                |> Option.map (fun (name, value) ->
                    sprintf "%s: %s %.2f" (%"stats.skillchart.highest") name value, value)
            | _ -> None

        match strongest with
        | Some (text, value) ->
            Text.fill_b(
                Style.font,
                text,
                Rect.FromSize(left, bounds.Top + 148.0f, width, 26.0f),
                (Difficulty.msd_color value, Colors.shadow_2),
                Alignment.LEFT
            )
        | None -> ()

        let progress =
            match state with
            | Some s when not s.Complete && s.Total > 0 ->
                Some(float32 s.Done / float32 s.Total, sprintf "%s %i/%i" (%"stats.skillchart.calculating") s.Done s.Total)
            | _ -> None

        line
            176.0f
            (match progress with
             | Some (_, text) -> text
             | None -> %"stats.skillchart.explanation")

        let bar_bounds = Rect.FromSize(left, bounds.Bottom - 45.0f, width, 30.0f)
        Render.rect (bar_bounds.Translate(0.0f, 8.0f)) Colors.black
        Render.rect bar_bounds !*Palette.DARKER
        Render.rect (bar_bounds.SlicePercentL(min 1.0f (overall / 100.0f))) overall_accent

        match progress with
        | Some (fraction, _) ->
            let progress_bar = Rect.FromSize(left, bounds.Bottom - 45.0f, width, 30.0f)
            Render.rect (progress_bar.SlicePercentL(fraction)) Colors.yellow_accent.O2
        | None -> ()

/// Saved skill charts, kept in a folder on disk - "Live" is your scores as they are right now.
type private SkillChartProfilePanel() =
    inherit Container(NodeType.Leaf)

    let selector_host = SwapContainer()
    let mutable built_for: string array = [||]

    let rebuild () : unit =
        let names =
            Array.append [| SkillChartView.LIVE |] (SkillChartView.list () |> Array.map (fun profile -> profile.Name))

        if names <> built_for then
            built_for <- names

            let options =
                names
                |> Array.map (fun name ->
                    let label =
                        if name = SkillChartView.LIVE then
                            %"stats.skillchart.profiles.live"
                        else
                            name

                    name, Icons.CHEVRON_LEFT + "    " + label + "    " + Icons.CHEVRON_RIGHT)

            selector_host.Current <- Selector(options, SkillChartView.selected) :> Widget

    let new_profile () : unit =
        let existing = SkillChartView.list () |> Array.map (fun profile -> profile.Name)
        let mutable index = existing.Length + 1

        while Array.contains (sprintf "Profile %i" index) existing do
            index <- index + 1

        SkillChartView.save_current (sprintf "Profile %i" index)

    override this.Draw() : unit =
        Render.rect this.Bounds Colors.shadow_2.O2

        let bounds = this.Bounds
        let left = bounds.Left + 20.0f
        let width = bounds.Width - 40.0f

        Text.fill_b(
            Style.font,
            Icons.FOLDER + "  " + %"stats.skillchart.profiles",
            Rect.FromSize(left, bounds.Top + 15.0f, width, 34.0f),
            Colors.text_subheading,
            Alignment.LEFT
        )

        // the switcher sits in a dark row so it reads as something you can cycle through
        if selector_host.Bounds.Height > 0.0f then
            Render.rect (selector_host.Bounds.Expand(10.0f, 6.0f)) !*Palette.DARKER

        let hint =
            if SkillChartView.is_live () then
                %"stats.skillchart.profiles.live_hint"
            else
                %"stats.skillchart.profiles.saved_hint"

        // what has been merged in, or where the profiles live when nothing has
        let footer =
            let merged = SkillChartView.merged_count ()

            if merged > 0 then
                sprintf
                    "%s: %i (%s)"
                    (%"stats.skillchart.profiles.merged")
                    merged
                    (String.Join(", ", SkillChartView.merged_sources ()))
            else
                sprintf "%s (%i)" (%"stats.skillchart.profiles.folder") (SkillChartView.list ()).Length

        Text.fill_b(
            Style.font,
            hint,
            Rect.FromSize(left, bounds.Top + 118.0f, width, 22.0f),
            Colors.text_greyout,
            Alignment.LEFT
        )

        Text.fill_b(
            Style.font,
            footer,
            Rect.FromSize(left, bounds.Top + 142.0f, width, 22.0f),
            Colors.text_greyout,
            Alignment.LEFT
        )

        base.Draw()

    override this.Init(parent: Widget) : unit =
        SkillChartView.refresh()
        rebuild()

        let delete_button = CardButton(%"stats.skillchart.profiles.delete", SkillChartView.delete_current)
        delete_button.Disabled <- (fun () -> SkillChartView.is_live())

        // a saved profile is a snapshot, so this is how its progress gets carried into Live
        let merge_button = CardButton(%"stats.skillchart.profiles.merge", SkillChartView.merge_current)
        merge_button.Disabled <- (fun () -> SkillChartView.is_live())

        let clear_button = CardButton(%"stats.skillchart.profiles.clear_merged", SkillChartView.clear_merged)
        clear_button.Disabled <- (fun () -> SkillChartView.merged_count() = 0)

        this.Add(
            selector_host.Position(Position.ShrinkT(62.0f).SliceT(50.0f).ShrinkX(20.0f)),

            // each row is its own band, or the two would draw on top of each other
            merge_button.Position(Position.SliceB(84.0f).SliceT(36.0f).ShrinkX(20.0f).SlicePercentL(0.48f)),

            clear_button.Position(Position.SliceB(84.0f).SliceT(36.0f).ShrinkX(20.0f).ShrinkPercentL(0.52f)),

            CardButton(%"stats.skillchart.profiles.save", new_profile)
                .Position(Position.SliceB(44.0f).SliceT(36.0f).ShrinkX(20.0f).SlicePercentL(0.48f)),

            delete_button.Position(Position.SliceB(44.0f).SliceT(36.0f).ShrinkX(20.0f).ShrinkPercentL(0.52f))
        )

        base.Init(parent)

    override this.Update(elapsed_ms: float, moved: bool) : unit =
        rebuild()
        base.Update(elapsed_ms, moved)

/// One bar per skillset, with the overall rating first - the same reading order as the chart's
/// skillsets on the level select, so the two numbers can be compared directly.
type private SkillChartBars() =
    inherit StaticWidget(NodeType.None)

    override this.Draw() : unit =
        Render.rect this.Bounds Colors.shadow_2.O2

        let state = SkillChartView.current ()
        let bounds = this.Bounds
        let left = bounds.Left + 20.0f
        let width = bounds.Width - 40.0f

        Text.fill_b(
            Style.font,
            %"stats.skillchart.skillset",
            Rect.FromSize(left, bounds.Top + 15.0f, width, 32.0f),
            Colors.text_greyout,
            Alignment.LEFT
        )

        Text.fill_b(
            Style.font,
            %"stats.skillchart.rating",
            Rect.FromSize(left, bounds.Top + 15.0f, width, 32.0f),
            Colors.text_greyout,
            Alignment.RIGHT
        )

        match state with
        | Some s when s.Scores > 0 ->
            let rows =
                Array.append
                    [| (%"stats.skillchart.overall", s.Overall, true) |]
                    (Array.zip PlayerRating.SKILLSETS s.Skillsets
                     |> Array.sortByDescending snd
                     |> Array.map (fun (name, value) -> name, value, false))

            let area_top = bounds.Top + 56.0f
            let area_height = bounds.Height - 80.0f
            let row_height = min 62.0f (area_height / float32 rows.Length)
            let strongest = rows |> Array.fold(fun best (_, value, _) -> max best value) 25.0f
            let label_height = min 34.0f (row_height * 0.7f)
            let bar_height = min 22.0f (row_height * 0.36f)
            let track_left = left + 220.0f
            let track_width = max 100.0f (width - 340.0f)

            for i in 0 .. rows.Length - 1 do
                let name, value, is_overall = rows.[i]
                let row_top = area_top + float32 i * row_height
                let text_y = row_top + row_height * 0.5f - label_height * 0.5f

                Text.fill_b(
                    Style.font,
                    name,
                    Rect.FromSize(left, text_y, 210.0f, label_height),
                    (if is_overall then Colors.text else Colors.text_subheading),
                    Alignment.LEFT
                )

                let track =
                    Rect.FromSize(track_left, row_top + row_height * 0.5f - bar_height * 0.5f, track_width, bar_height)

                Render.rect track !*Palette.DARKER

                let accent = Difficulty.msd_color value
                Render.rect (track.SlicePercentL(min 1.0f (value / strongest))) accent

                Text.fill_b(
                    Style.font,
                    sprintf "%.2f" value,
                    Rect.FromSize(track.Right + 20.0f, text_y, 100.0f, label_height),
                    (accent, Colors.shadow_2),
                    Alignment.RIGHT
                )
        | _ ->
            Text.fill_b(
                Style.font,
                %"stats.skillchart.calculating",
                Rect.FromSize(left, bounds.Top + 60.0f, width, 34.0f),
                Colors.text_greyout,
                Alignment.LEFT
            )

/// The scores each rating is made of - the 50 strongest for whichever skillset is selected.
type private SkillChartTopScores() =
    inherit Container(NodeType.Leaf)

    let filter = Setting.simple 0
    let mutable scroll = 0.0f

    let filter_selector =
        Array.append
            [| 0, %"stats.skillchart.overall" |]
            (PlayerRating.SKILLSETS |> Array.mapi (fun i name -> i + 1, name))
        |> Array.map (fun (value, label) ->
            value, Icons.CHEVRON_LEFT + "    " + label + "    " + Icons.CHEVRON_RIGHT)
        |> fun options -> Selector(options, filter)

    let ROW_HEIGHT = 24.0f
    let HEADER_HEIGHT = 56.0f

    let entries () : PlayerRating.ScoreRating array =
        match SkillChartView.current () with
        | Some s when filter.Value >= 0 && filter.Value < s.TopScores.Length -> s.TopScores.[filter.Value]
        | _ -> [||]

    let visible_rows (height: float32) : int =
        max 1 (int (floor ((height - HEADER_HEIGHT - 16.0f) / ROW_HEIGHT)))

    override this.Draw() : unit =
        Render.rect this.Bounds Colors.shadow_2.O2

        let bounds = this.Bounds
        let left = bounds.Left + 20.0f
        let width = bounds.Width - 40.0f
        let entries = entries ()

        Text.fill_b(
            Style.font,
            sprintf "%s (%i)" (%"stats.skillchart.topscores") entries.Length,
            Rect.FromSize(left, bounds.Top + 12.0f, width * 0.45f, 32.0f),
            Colors.text_subheading,
            Alignment.LEFT
        )

        // the skillset switcher gets the same dark row as the profile one
        if filter_selector.Bounds.Height > 0.0f then
            Render.rect (filter_selector.Bounds.Expand(10.0f, 3.0f)) !*Palette.DARKER

        let rows_area_top = bounds.Top + HEADER_HEIGHT
        let visible = visible_rows bounds.Height

        if entries.Length = 0 then
            Text.fill_b(
                Style.font,
                %"stats.skillchart.topscores.empty",
                Rect.FromSize(left, rows_area_top + 6.0f, width, 28.0f),
                Colors.text_greyout,
                Alignment.LEFT
            )
        else
            let first = int scroll

            for i in 0 .. visible - 1 do
                let index = first + i

                if index < entries.Length then
                    let entry = entries.[index]
                    let row_y = rows_area_top + float32 i * ROW_HEIGHT

                    if i % 2 = 0 then
                        Render.rect (Rect.FromSize(left - 8.0f, row_y, width + 16.0f, ROW_HEIGHT)) Colors.white.O1

                    Text.fill_b(
                        Style.font,
                        sprintf "%i" (index + 1),
                        Rect.FromSize(left, row_y, 40.0f, ROW_HEIGHT),
                        Colors.text_greyout,
                        Alignment.LEFT
                    )

                    Text.fill_b(
                        Style.font,
                        (if entry.DifficultyName = "" then
                             entry.Title
                         else
                             sprintf "%s [%s]" entry.Title entry.DifficultyName),
                        Rect.FromSize(left + 45.0f, row_y, max 80.0f (width - 445.0f), ROW_HEIGHT),
                        Colors.text_subheading,
                        Alignment.LEFT
                    )

                    // the skillset this score is strongest in - what it mostly contributes to
                    let strongest =
                        let mutable best = 1

                        for skillset in 2 .. PlayerRating.SKILLSETS.Length do
                            if entry.Values.[skillset] > entry.Values.[best] then
                                best <- skillset

                        best

                    Text.fill_b(
                        Style.font,
                        sprintf "%s %.2f" PlayerRating.SKILLSETS.[strongest - 1] entry.Values.[strongest],
                        Rect.FromSize(left + width - 390.0f, row_y, 170.0f, ROW_HEIGHT),
                        Colors.text_greyout,
                        Alignment.RIGHT
                    )

                    Text.fill_b(
                        Style.font,
                        sprintf "%.2fx" (float entry.Rate),
                        Rect.FromSize(left + width - 195.0f, row_y, 65.0f, ROW_HEIGHT),
                        Colors.text_greyout,
                        Alignment.RIGHT
                    )

                    Text.fill_b(
                        Style.font,
                        sprintf "%.2f" entry.Values.[filter.Value],
                        Rect.FromSize(left + width - 120.0f, row_y, 120.0f, ROW_HEIGHT),
                        (Difficulty.msd_color entry.Values.[filter.Value], Colors.shadow_2),
                        Alignment.RIGHT
                    )

        base.Draw()

    override this.Init(parent: Widget) : unit =
        this.Add(
            filter_selector.Position(
                Position.ShrinkT(8.0f).SliceT(40.0f).ShrinkPercentL(0.55f).ShrinkR(20.0f)
            )
        )

        base.Init(parent)

    override this.Update(elapsed_ms: float, moved: bool) : unit =
        base.Update(elapsed_ms, moved)

        let most = max 0.0f (float32 (entries().Length - visible_rows this.Bounds.Height))

        if Mouse.hover this.Bounds && Mouse.scroll() <> 0.0f then
            scroll <- Math.Clamp(scroll - Mouse.scroll() * 2.0f, 0.0f, most)

        if scroll > most then
            scroll <- most

type SkillChartTab() =
    inherit Container(NodeType.Leaf)

    override this.Init(parent: Widget) : unit =
        PlayerRating.recalculate()
        SkillChartView.refresh()

        this.Add(
            SkillChartRating()
                .Position(Position.SlicePercentL(0.4f).ShrinkT(150.0f).SliceT(250.0f).ShrinkX(40.0f)),

            SkillChartProfilePanel()
                .Position(Position.SlicePercentL(0.4f).ShrinkT(430.0f).SliceT(250.0f).ShrinkX(40.0f)),

            SkillChartBars()
                .Position(Position.ShrinkPercentL(0.4f).ShrinkT(50.0f).SliceT(420.0f).ShrinkX(40.0f)),

            SkillChartTopScores()
                .Position(Position.ShrinkPercentL(0.4f).ShrinkT(490.0f).ShrinkB(80.0f).ShrinkX(40.0f))
        )

        base.Init(parent)
