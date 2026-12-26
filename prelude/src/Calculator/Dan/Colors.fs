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
    /// `Stops` is the colour ramp, `Direction` is the axis it runs along in the glyph's own box,
    /// `(0, 1)` being straight down. The letters whose art changes hue several times run mostly
    /// sideways as well as down, which is why a purely vertical wash never matched them.
    type GlyphGradient =
        {
            Stops: Color array
            Direction: float32 * float32
            Rim: Color
        }

        member this.Top = this.Stops.[0]
        member this.Bottom = this.Stops.[this.Stops.Length - 1]

    /// An outline on text this small just fills the counters in, so the dan points get the colours
    /// without it
    let no_rim: Color = Color.FromArgb(0, 0, 0, 0)

    /// straight down
    let private down = 0.0f, 1.0f

    /// down and to the right, the axis the multi-hue letters are painted along
    let private across = 0.94f, 0.34f

    let private glyph
        (rim: int * int * int)
        (direction: float32 * float32)
        (stops: (int * int * int) array)
        : GlyphGradient =
        { Stops = stops |> Array.map rgb
          Direction = direction
          Rim = rgb rim }

    /// 1st to 10th dan, the number symbols
    let private NUMERIC_GLYPH =
        glyph (40, 26, 15) down [| (240, 214, 180); (198, 163, 124); (138, 100, 70) |]

    let private LETTER_GLYPHS: Map<string, GlyphGradient> =
        Map.ofList
            [
                // blue-violet, violet, magenta, crimson, orange, yellow - sampled off the alpha art
                "α",
                glyph
                    (30, 4, 31)
                    across
                    [| (88, 76, 194)
                       (119, 75, 170)
                       (179, 74, 124)
                       (231, 73, 85)
                       (233, 91, 65)
                       (219, 126, 57)
                       (202, 176, 51) |]
                // orange into lemon
                "β", glyph (58, 30, 8) down [| (250, 132, 58); (252, 196, 80); (255, 236, 104) |]
                // red, crimson, violet, blue, cyan, mint, green - sampled off the gamma art
                "γ",
                glyph
                    (32, 23, 9)
                    across
                    [| (208, 26, 28)
                       (200, 60, 100)
                       (170, 50, 155)
                       (110, 60, 205)
                       (55, 100, 225)
                       (60, 190, 200)
                       (70, 200, 150)
                       (45, 160, 70) |]
                // orange into violet
                "δ", glyph (26, 12, 40) down [| (252, 162, 52); (150, 80, 170); (74, 36, 110) |]
                // cream, pink, crimson, plum, navy, blue, mist - sampled off the epsilon art
                "ε",
                glyph
                    (9, 30, 12)
                    (0.64f, 0.77f)
                    [| (246, 240, 226)
                       (246, 174, 167)
                       (197, 51, 95)
                       (112, 40, 99)
                       (25, 71, 128)
                       (24, 117, 157)
                       (161, 179, 183) |]
                // coral into blue-teal - the old tail went green, which the art does not
                "ζ", glyph (14, 32, 34) down [| (246, 86, 80); (150, 96, 168); (28, 158, 190) |]
                "η", glyph (12, 2, 3) down [| (150, 24, 30); (96, 12, 18); (58, 4, 8) |]
                // theta follows eta, a shade lighter so the two still read as different symbols
                "θ", glyph (10, 2, 3) down [| (140, 26, 34); (86, 10, 16); (52, 4, 8) |]
                "ι", glyph (16, 16, 20) down [| (232, 232, 238); (168, 168, 180); (112, 112, 124) |]
                "κ", glyph (10, 10, 12) down [| (176, 176, 180); (120, 120, 126); (66, 66, 72) |]
            ]

    let private fallback_glyph = glyph (20, 4, 10) down [| (247, 64, 128); (170, 40, 80) |]

    let glyph_gradient (tier: DanTier) : GlyphGradient =
        match tier with
        | DanTier.Numeric n when n >= 1 && n <= 10 -> NUMERIC_GLYPH
        | DanTier.Letter c -> LETTER_GLYPHS.TryFind c |> Option.defaultValue fallback_glyph
        | DanTier.Ln n when n >= 1 && n <= 10 -> NUMERIC_GLYPH
        | DanTier.Ln _ -> fallback_glyph
        | DanTier.SevenK 0 -> glyph (6, 30, 44) down [| (120, 220, 240); (24, 140, 176) |]
        | DanTier.SevenK n when n >= 1 && n <= 10 -> NUMERIC_GLYPH
        | DanTier.SevenK n when n >= 11 && n <= 14 ->
            let base_color = SEVENK_NAMED.[n - 11]

            glyph
                (16, 16, 20)
                down
                [| (int base_color.R, int base_color.G, int base_color.B)
                   (int base_color.R / 2, int base_color.G / 2, int base_color.B / 2) |]
        | DanTier.SevenK _ ->
            let base_color = SEVENK_NAMED.[3]

            glyph
                (16, 16, 20)
                down
                [| (int base_color.R, int base_color.G, int base_color.B)
                   (int base_color.R / 2, int base_color.G / 2, int base_color.B / 2) |]
        | _ -> fallback_glyph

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
