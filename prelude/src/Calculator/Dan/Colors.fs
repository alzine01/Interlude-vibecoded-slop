namespace Prelude.Calculator.Dan

open Prelude

module DanColors =

    let private rgb (r: int, g: int, b: int) : Color = Color.FromArgb(255, r, g, b)

    let private NUMERIC: Color array =
        [|
            rgb (118, 199, 255)
            rgb (113, 180, 255)
            rgb (115, 166, 255)
            rgb (120, 155, 255)
            rgb (139, 152, 255)
            rgb (166, 146, 255)
            rgb (196, 143, 255)
            rgb (235, 160, 114)
            rgb (255, 175, 99)
            rgb (255, 199, 108)
        |]

    let private SEVENK_ZERO = rgb (90, 210, 230)

    let private SEVENK_NAMED: Color array =
        [|
            rgb (255, 0, 0)
            rgb (255, 165, 0)
            rgb (0, 120, 255)
            rgb (200, 80, 220)
        |]

    let private LETTER_PRIMARY: Map<string, Color> =
        Map.ofList
            [
                "α", rgb (70, 60, 180)
                "β", rgb (255, 245, 180)
                "γ", rgb (255, 0, 0)
                "δ", rgb (95, 60, 125)
                "ε", rgb (215, 45, 95)
                "ζ", rgb (240, 130, 105)
                "η", rgb (215, 45, 95)
                "θ", rgb (145, 0, 0)
                "ι", rgb (75, 10, 10)
                "κ", rgb (125, 125, 125)
            ]

    let private LETTER_ACCENT: Map<string, Color> =
        Map.ofList
            [
                "α", rgb (220, 65, 80)
                "β", rgb (255, 165, 0)
                "γ", rgb (0, 60, 255)
                "δ", rgb (215, 130, 50)
                "ε", rgb (30, 80, 150)
                "ζ", rgb (130, 190, 225)
                "η", rgb (200, 80, 70)
                "θ", rgb (200, 80, 70)
                "ι", rgb (145, 50, 50)
                "κ", rgb (125, 125, 125)
            ]

    let private ETA_ACCENT = rgb (200, 80, 70)
    let private LN_FALLBACK = rgb (247, 64, 128)

    /// How a dan symbol is drawn - the packs draw them as gradient letters with a dark rim, not as
    /// flat coloured text, and the numbers carry a sepia/bronze body with a dark brown outline.
    type GlyphGradient =
        {
            Top: Color
            Bottom: Color
            Rim: Color
        }

    let private glyph (top: int * int * int) (bottom: int * int * int) (rim: int * int * int) : GlyphGradient =
        { Top = rgb top; Bottom = rgb bottom; Rim = rgb rim }

    /// 1st to 10th dan, the number symbols
    let private NUMERIC_GLYPH = glyph (236, 206, 170) (146, 106, 74) (40, 26, 15)

    let private LETTER_GLYPHS: Map<string, GlyphGradient> =
        Map.ofList
            [
                "α", glyph (74, 66, 200) (255, 178, 62) (28, 18, 48)
                "β", glyph (255, 138, 58) (255, 236, 96) (58, 30, 8)
                "γ", glyph (255, 58, 58) (62, 226, 154) (10, 40, 30)
                "δ", glyph (255, 160, 48) (92, 52, 142) (26, 12, 40)
                "ε", glyph (255, 88, 120) (214, 246, 255) (40, 10, 24)
                "ζ", glyph (246, 78, 74) (24, 180, 160) (14, 32, 34)
                "η", glyph (152, 20, 26) (68, 6, 10) (12, 2, 3)
                "θ", glyph (150, 62, 220) (82, 200, 232) (20, 8, 40)
                "ι", glyph (232, 232, 238) (118, 118, 130) (16, 16, 20)
                "κ", glyph (168, 168, 172) (72, 72, 78) (10, 10, 12)
            ]

    let glyph_gradient (tier: DanTier) : GlyphGradient =
        match tier with
        | DanTier.Numeric n when n >= 1 && n <= 10 -> NUMERIC_GLYPH
        | DanTier.Letter c ->
            match LETTER_GLYPHS.TryFind c with
            | Some gradient -> gradient
            | None -> { Top = LN_FALLBACK; Bottom = rgb (120, 30, 60); Rim = rgb (20, 4, 10) }
        | DanTier.Ln n when n >= 1 && n <= 10 -> NUMERIC_GLYPH
        | DanTier.Ln _ -> { Top = LN_FALLBACK; Bottom = rgb (120, 30, 60); Rim = rgb (20, 4, 10) }
        | DanTier.SevenK 0 -> { Top = rgb (120, 220, 240); Bottom = rgb (24, 140, 176); Rim = rgb (6, 30, 44) }
        | DanTier.SevenK n when n >= 1 && n <= 10 -> NUMERIC_GLYPH
        | DanTier.SevenK n when n >= 11 && n <= 14 ->
            let base_color = SEVENK_NAMED.[n - 11]

            { Top = base_color
              Bottom = Color.FromArgb(255, int base_color.R / 2, int base_color.G / 2, int base_color.B / 2)
              Rim = rgb (16, 16, 20) }
        | DanTier.SevenK _ ->
            let base_color = SEVENK_NAMED.[3]

            { Top = base_color
              Bottom = Color.FromArgb(255, int base_color.R / 2, int base_color.G / 2, int base_color.B / 2)
              Rim = rgb (16, 16, 20) }
        | _ -> { Top = LN_FALLBACK; Bottom = rgb (120, 30, 60); Rim = rgb (20, 4, 10) }

    let glyph_gradient_for_key (short: string, rice_key: string) : GlyphGradient =
        if short = "" then NUMERIC_GLYPH else glyph_gradient (DanTier.Letter short)

    let accent (tier: DanTier) : Color =
        match tier with
        | DanTier.Numeric n when n >= 1 && n <= 10 -> NUMERIC.[n - 1]
        | DanTier.Letter "κ" -> LETTER_PRIMARY.["κ"]
        | DanTier.Letter c ->
            match LETTER_ACCENT.TryFind c with
            | Some color -> color
            | None -> LN_FALLBACK
        | DanTier.Ln n when n >= 1 && n <= 10 -> NUMERIC.[n - 1]
        | DanTier.Ln _ -> LN_FALLBACK
        | DanTier.SevenK 0 -> SEVENK_ZERO
        | DanTier.SevenK n when n >= 1 && n <= 10 -> NUMERIC.[n - 1]
        | DanTier.SevenK n when n >= 11 && n <= 14 -> SEVENK_NAMED.[n - 11]
        | DanTier.SevenK _ -> SEVENK_NAMED.[3]
        | _ -> LN_FALLBACK

    let accent_for_key (short: string, rice_key: string) : Color =
        if rice_key = "Eta" then
            ETA_ACCENT
        else
            accent (DanTier.Letter short)
