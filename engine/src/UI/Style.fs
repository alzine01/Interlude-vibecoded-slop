namespace Percyqaz.Flux.UI

open Percyqaz.Common
open Percyqaz.Flux.Graphics
open Percyqaz.Flux.Audio

open System.Drawing

module Colors =

    let black = Color.Black
    let shadow_1 = Color.FromArgb(0xFF_050308)
    let shadow_2 = Color.FromArgb(0xFF_0a0911)

    let white = Color.White
    let grey_1 = Color.FromArgb(0xFF_cecfd9)
    let grey_2 = Color.FromArgb(0xFF_b4b3bc)
    let text = white, shadow_1
    let text_subheading = grey_1, shadow_2
    let text_greyout = grey_2, shadow_2

    let green_accent = Color.FromArgb(0xFF_43ef70)
    let green = Color.FromArgb(0xFF_1d9d4b)
    let green_shadow = Color.FromArgb(0xFF_0c4b24)
    let text_green = green_accent, green_shadow
    let text_green_2 = green_accent, shadow_1

    let cyan_accent = Color.FromArgb(0xFF_43e0ef)
    let cyan = Color.FromArgb(0xFF_1d869d)
    let cyan_shadow = Color.FromArgb(0xFF_084251)
    let text_cyan = cyan_accent, cyan_shadow
    let text_cyan_2 = cyan_accent, shadow_1

    let red_accent = Color.FromArgb(0xFF_ef5d57)
    let red = Color.FromArgb(0xFF_9c3736)
    let red_shadow = Color.FromArgb(0xFF_6e190d)
    let text_red = red_accent, red_shadow
    let text_red_2 = red_accent, shadow_1

    let pink_accent = Color.FromArgb(0xFF_ff85c0)
    let pink = Color.FromArgb(0xFF_bc4980)
    let pink_shadow = Color.FromArgb(0xFF_6c2d4d)
    let text_pink = pink_accent, pink_shadow
    let text_pink_2 = pink_accent, shadow_1

    let blue_accent = Color.FromArgb(0xFF_0032ff)
    let blue = Color.FromArgb(0xFF_001696)
    let blue_shadow = Color.FromArgb(0xFF_000450)
    let text_blue = blue_accent, blue_shadow

    let yellow_accent = Color.FromArgb(0xFF_ffe670)
    let text_yellow_2 = yellow_accent, shadow_1

[<AutoOpen>]
module ColorExtensions =

    type Color with
        member this.O1a a = Color.FromArgb(a / 4, this)
        member this.O2a a = Color.FromArgb(a / 2, this)
        member this.O3a a = Color.FromArgb(a * 7 / 8, this)
        member this.O4a a = Color.FromArgb(a, this)

        member this.O0 = Color.FromArgb(0, this)
        member this.O1 = Color.FromArgb(63, this)
        member this.O2 = Color.FromArgb(127, this)
        member this.O3 = Color.FromArgb(223, this)
        member this.O4 = Color.FromArgb(255, this)

module Style =

    // todo: auto-open padding constants
    // todo: create PAD, PAD2, PAD3, PAD4 constants for shorthand multiples of 5
    [<Literal>]
    let PADDING = 5.0f

    let mutable font = Unchecked.defaultof<SpriteFont>

    let mutable hover = SoundEffect.Default
    let mutable click = SoundEffect.Default
    let mutable text_open = SoundEffect.Default
    let mutable text_close = SoundEffect.Default
    let mutable key = SoundEffect.Default
    let mutable notify_error = SoundEffect.Default
    let mutable notify_info = SoundEffect.Default
    let mutable notify_system = SoundEffect.Default
    let mutable notify_task = SoundEffect.Default

type PaletteColor =
    {
        Alpha: int
        /// How dark the colour is when tinting with the accent colour (light mode)
        Brightness: float32
        /// How much the colour is pushed towards white (light mode)
        White: float32
        /// Lightness of the surface in dark mode (0 = black, 1 = white)
        DarkLightness: float32
        /// How much the accent colour tints the surface in dark mode (0 = neutral grey, 1 = full accent hue)
        DarkTint: float32
        /// How much the surface is whitened in dark mode, used for outlines and borders
        DarkWhite: float32
    }

    member this.Lerp(other: PaletteColor, amount: float32) : PaletteColor =
        {
            Alpha = lerp amount (float32 this.Alpha) (float32 other.Alpha) |> int
            Brightness = lerp amount this.Brightness other.Brightness
            White = lerp amount this.White other.White
            DarkLightness = lerp amount this.DarkLightness other.DarkLightness
            DarkTint = lerp amount this.DarkTint other.DarkTint
            DarkWhite = lerp amount this.DarkWhite other.DarkWhite
        }

    member this.O1 = { this with Alpha = 63 }
    member this.O2 = { this with Alpha = 127 }
    member this.O3 = { this with Alpha = 223 }

module Palette =

    let accent_color = Animation.Color(Color.Blue)
    let set_accent_color col = accent_color.Target <- col

    /// When enabled, panels are near-black with a subtle tint of the accent colour
    /// instead of the default accent-tinted glass panels
    let mutable dark_mode = false

    /// The original colouring: accent colour, darkened by 'brightness' and washed towards white by 'white'
    let color (alpha, brightness, white) =
        let accent_color = accent_color.Value
        let r = float32 accent_color.R
        let g = float32 accent_color.G
        let b = float32 accent_color.B
        let rd = (255.0f - r * brightness) * white
        let gd = (255.0f - g * brightness) * white
        let bd = (255.0f - b * brightness) * white

        Color.FromArgb(
            alpha,
            int((r + rd) * brightness) |> min 255,
            int((g + gd) * brightness) |> min 255,
            int((b + bd) * brightness) |> min 255
        )

    let WHITE =
        { Alpha = 255; Brightness = 1f; White = 1f; DarkLightness = 1f; DarkTint = 0f; DarkWhite = 0f }

    let DARKER =
        { Alpha = 255; Brightness = 0.25f; White = 0.15f; DarkLightness = 0.045f; DarkTint = 0.55f; DarkWhite = 0f }

    let DARK =
        { Alpha = 255; Brightness = 0.5f; White = 0.2f; DarkLightness = 0.075f; DarkTint = 0.45f; DarkWhite = 0f }

    let DARK_100 = { DARK with Alpha = 100 }

    let MAIN =
        { Alpha = 255; Brightness = 0.9f; White = 0.0f; DarkLightness = 0.17f; DarkTint = 0.5f; DarkWhite = 0f }

    let MAIN_100 = { MAIN with Alpha = 100 }

    /// The accent colour itself - use this for progress bars, separators and other elements
    /// that should stay vibrant in both light and dark mode
    let ACCENT =
        { Alpha = 255; Brightness = 1.0f; White = 0.0f; DarkLightness = 1.0f; DarkTint = 1.0f; DarkWhite = 0f }

    let HIGHLIGHT_100 = { ACCENT with Alpha = 100 }

    let LIGHT =
        { Alpha = 255; Brightness = 1.0f; White = 0.45f; DarkLightness = 0.185f; DarkTint = 0.35f; DarkWhite = 0.12f }

    let LIGHTER =
        { Alpha = 255; Brightness = 1.0f; White = 0.7f; DarkLightness = 0.3f; DarkTint = 0.35f; DarkWhite = 0.25f }

    let HOVER = { LIGHT with Alpha = 127 }
    let SELECTED = { LIGHTER with Alpha = 127 }

    /// The accent colour, normalised so that its brightest channel is 1
    /// This keeps the hue while making sure it stands out on a dark background
    let private accent_hue () =
        let col = accent_color.Value
        let r = float32 col.R
        let g = float32 col.G
        let b = float32 col.B
        let brightest = max r (max g b)

        if brightest <= 0.0f then
            (1.0f, 1.0f, 1.0f)
        else
            (r / brightest, g / brightest, b / brightest)

    /// A near-black surface tinted with the accent colour, for dark mode
    let private dark_color (p: PaletteColor) : Color =
        let hr, hg, hb = accent_hue ()
        let tint = p.DarkTint

        let shade (hue: float32) = p.DarkLightness * (1.0f - tint + tint * hue)
        let whiten (v: float32) = v + (1.0f - v) * p.DarkWhite

        let channel (hue: float32) =
            int (whiten(shade hue) * 255.0f) |> max 0 |> min 255

        Color.FromArgb(p.Alpha, channel hr, channel hg, channel hb)

    /// Resolves a palette entry to the colour it should be drawn as, based on the current mode
    let color_of (p: PaletteColor) : Color =
        if dark_mode then
            dark_color p
        else
            color (p.Alpha, p.Brightness, p.White)

    /// A bright colour for text and icons that sit on top of a panel, readable in both modes
    let bright_text () : Color =
        if dark_mode then Colors.grey_1 else color (255, 1.0f, 0.45f)

    /// A dark, translucent backdrop to draw text on top of, following the accent colour in light mode
    let shadow (alpha: int) : Color =
        if dark_mode then Color.FromArgb(alpha, 0, 0, 0) else color (alpha, 0.5f, 0.0f)

    let transition (f: Animation.Fade) (a: PaletteColor) (b: PaletteColor) =
        fun () -> color_of (a.Lerp(b, f.Value))

    let text (a: unit -> Color) (b: unit -> Color) = fun () -> (a(), b())

[<AutoOpen>]
module PaletteOperators =

    let (!%) (p: PaletteColor) = fun () -> Palette.color_of p

    let (!*) (p: PaletteColor) = Palette.color_of p
