namespace Interlude.Features.Stats

open Percyqaz.Flux.UI
open Percyqaz.Flux.Graphics
open Prelude
open Interlude.UI
open Interlude.Features.LevelSelect

/// Your overall rating, as one big number with an accent bar under it - the same shape as the level
/// card on the Overview tab, so the two read as part of the same page.
type private SkillChartRating() =
    inherit StaticWidget(NodeType.None)

    override this.Draw() : unit =
        Render.rect this.Bounds Colors.shadow_2.O2

        let state = PlayerRating.current ()
        let overall = state |> Option.map (fun s -> s.Overall) |> Option.defaultValue 0.0f
        let bounds = this.Bounds
        let left = bounds.Left + 20.0f
        let width = bounds.Width - 40.0f

        Text.fill_b(
            Style.font,
            sprintf "%.2f" overall,
            Rect.FromSize(left, bounds.Top + 10.0f, width, 95.0f),
            Colors.text,
            Alignment.LEFT
        )

        let stat (line: int) (text: string) : unit =
            Text.fill_b(
                Style.font,
                text,
                Rect.FromSize(left, bounds.Top + 20.0f + float32 line * 40.0f, width, 35.0f),
                Colors.text_subheading,
                Alignment.RIGHT
            )

        match state with
        | Some s ->
            stat 0 (sprintf "%i %s" s.Charts (%"stats.skillchart.charts"))
            stat 1 (sprintf "%i %s" s.Scores (%"stats.skillchart.scores"))
        | None ->
            stat 0 "--"
            stat 1 "--"

        let bar = Rect.FromSize(left, bounds.Bottom - 45.0f, width, 30.0f)
        Render.rect (bar.Translate(0.0f, 8.0f)) Colors.black
        Render.rect bar !*Palette.DARKER
        Render.rect (bar.SlicePercentL(min 1.0f (overall / 100.0f))) !*Palette.ACCENT

        Text.fill_b(
            Style.font,
            %"stats.skillchart.overall",
            Rect.FromSize(left, bounds.Bottom - 85.0f, width, 30.0f),
            Colors.text_greyout,
            Alignment.LEFT
        )

        Text.fill_b(
            Style.font,
            sprintf "%.2f / 100" overall,
            Rect.FromSize(left, bounds.Bottom - 85.0f, width, 30.0f),
            Colors.text_greyout,
            Alignment.RIGHT
        )

/// What the rating is built from, and how far along the calculation is.
type private SkillChartBasis() =
    inherit StaticWidget(NodeType.None)

    override this.Draw() : unit =
        Render.rect this.Bounds Colors.shadow_2.O2

        let state = PlayerRating.current ()
        let bounds = this.Bounds
        let left = bounds.Left + 20.0f
        let width = bounds.Width - 40.0f

        let headline, accent =
            match state with
            | Some s when s.Complete -> sprintf "%i %s" s.Scores (%"stats.skillchart.scores"), Colors.green_accent
            | Some s -> sprintf "%s %i/%i" (%"stats.skillchart.calculating") s.Done s.Total, Colors.yellow_accent
            | None -> %"stats.skillchart.calculating", Colors.yellow_accent

        Text.fill_b(
            Style.font,
            headline,
            Rect.FromSize(left, bounds.Top + 15.0f, width, 45.0f),
            (accent, Colors.shadow_2),
            Alignment.LEFT
        )

        let line (index: int) (text: string) : unit =
            Text.fill_b(
                Style.font,
                text,
                Rect.FromSize(left, bounds.Top + 75.0f + float32 index * 35.0f, width, 30.0f),
                Colors.text_subheading,
                Alignment.LEFT
            )

        match state with
        | Some s when s.NoBridge -> line 0 %"stats.skillchart.no_bridge"
        | Some s when s.Scores = 0 -> line 0 %"stats.skillchart.no_scores"
        | Some s ->
            line 0 (sprintf "%i %s" s.Charts (%"stats.skillchart.charts"))

            let strongest =
                Array.zip PlayerRating.SKILLSETS s.Skillsets
                |> Array.sortByDescending snd
                |> Array.tryHead

            match strongest with
            | Some (name, value) -> line 1 (sprintf "%s: %s %.2f" (%"stats.skillchart.highest") name value)
            | None -> ()
        | None -> line 0 %"stats.skillchart.calculating"

        Text.fill_b(
            Style.font,
            %"stats.skillchart.explanation",
            Rect.FromSize(left, bounds.Bottom - 105.0f, width, 30.0f),
            Colors.text_greyout,
            Alignment.LEFT
        )

        // progress while the scores are still being rated
        match state with
        | Some s when not s.Complete && s.Total > 0 ->
            let bar = Rect.FromSize(left, bounds.Bottom - 55.0f, width, 20.0f)
            Render.rect (bar.Translate(0.0f, 6.0f)) Colors.black
            Render.rect bar !*Palette.DARKER
            Render.rect (bar.SlicePercentL(float32 s.Done / float32 s.Total)) !*Palette.ACCENT
        | _ -> ()

/// One bar per skillset, strongest first - the same reading order as the chart's skillsets on the
/// level select, so the two numbers can be compared directly.
type private SkillChartBars() =
    inherit StaticWidget(NodeType.None)

    override this.Draw() : unit =
        Render.rect this.Bounds Colors.shadow_2.O2

        let state = PlayerRating.current ()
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
            let skills = Array.zip PlayerRating.SKILLSETS s.Skillsets |> Array.sortByDescending snd
            let area_top = bounds.Top + 60.0f
            let area_height = bounds.Height - 90.0f
            let row_height = min 70.0f (area_height / float32 skills.Length)
            let strongest = skills |> Array.fold(fun best (_, value) -> max best value) 25.0f
            let label_height = min 36.0f (row_height * 0.7f)
            let bar_height = min 24.0f (row_height * 0.36f)
            let track_left = left + 220.0f
            let track_width = max 120.0f (width - 340.0f)

            for i in 0 .. skills.Length - 1 do
                let name, value = skills.[i]
                let row_top = area_top + float32 i * row_height
                let text_y = row_top + row_height * 0.5f - label_height * 0.5f

                Text.fill_b(
                    Style.font,
                    name,
                    Rect.FromSize(left, text_y, 210.0f, label_height),
                    Colors.text_subheading,
                    Alignment.LEFT
                )

                let track =
                    Rect.FromSize(
                        track_left,
                        row_top + row_height * 0.5f - bar_height * 0.5f,
                        track_width,
                        bar_height
                    )

                Render.rect track !*Palette.DARKER
                Render.rect (track.SlicePercentL(min 1.0f (value / strongest))) !*Palette.ACCENT

                Text.fill_b(
                    Style.font,
                    sprintf "%.2f" value,
                    Rect.FromSize(track.Right + 20.0f, text_y, 100.0f, label_height),
                    Colors.text,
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

type SkillChartTab() =
    inherit Container(NodeType.Leaf)

    override this.Init(parent: Widget) : unit =
        PlayerRating.recalculate ()

        this.Add(
            SkillChartRating()
                .Position(Position.SlicePercentL(0.4f).ShrinkT(150.0f).SliceT(250.0f).ShrinkX(40.0f)),

            SkillChartBasis()
                .Position(Position.SlicePercentL(0.4f).ShrinkT(450.0f).SliceT(250.0f).ShrinkX(40.0f)),

            SkillChartBars()
                .Position(Position.ShrinkPercentL(0.4f).ShrinkT(50.0f).ShrinkB(80.0f).ShrinkX(40.0f))
        )

        base.Init(parent)
