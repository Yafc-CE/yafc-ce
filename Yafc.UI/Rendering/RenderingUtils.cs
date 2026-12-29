using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using SDL2;
using Yafc.Core;

namespace Yafc.UI;

public static class RenderingUtils {
    public static readonly IntPtr cursorCaret = SDL.SDL_CreateSystemCursor(SDL.SDL_SystemCursor.SDL_SYSTEM_CURSOR_IBEAM);
    public static readonly IntPtr cursorArrow = SDL.SDL_CreateSystemCursor(SDL.SDL_SystemCursor.SDL_SYSTEM_CURSOR_ARROW);
    public static readonly IntPtr cursorHand = SDL.SDL_CreateSystemCursor(SDL.SDL_SystemCursor.SDL_SYSTEM_CURSOR_HAND);
    public static readonly IntPtr cursorHorizontalResize = SDL.SDL_CreateSystemCursor(SDL.SDL_SystemCursor.SDL_SYSTEM_CURSOR_SIZEWE);
    public static readonly IntPtr cursorWait = SDL.SDL_CreateSystemCursor(SDL.SDL_SystemCursor.SDL_SYSTEM_CURSOR_WAIT);

    /// <summary>
    /// Shows the wait (hourglass/spinner) cursor until the returned scope is disposed, then restores the previous cursor.
    /// Use this around long work on the UI thread that has no progress window of its own.
    /// </summary>
    public static WaitCursorScope ShowWaitCursor() => new(SDL.SDL_GetCursor());

    public readonly struct WaitCursorScope : IDisposable {
        private readonly IntPtr previousCursor;

        internal WaitCursorScope(IntPtr previousCursor) {
            this.previousCursor = previousCursor;
            SDL.SDL_SetCursor(cursorWait);
        }

        public void Dispose() => SDL.SDL_SetCursor(previousCursor == IntPtr.Zero ? cursorArrow : previousCursor);
    }

    public const byte SEMITRANSPARENT = 100;

    private static SDL.SDL_Color ColorFromHex(int hex) => new SDL.SDL_Color { r = (byte)(hex >> 16), g = (byte)(hex >> 8), b = (byte)hex, a = 255 };

    public static readonly SDL.SDL_Color Black = new SDL.SDL_Color { a = 255 };
    public static readonly SDL.SDL_Color White = new SDL.SDL_Color { r = 255, g = 255, b = 255, a = 255 };
    public static readonly SDL.SDL_Color MutedGrey = new SDL.SDL_Color { r = 0xA0, g = 0xA0, b = 0xA0, a = 255 };
    public static readonly SDL.SDL_Color BlackTransparent = new SDL.SDL_Color { a = SEMITRANSPARENT };
    public static readonly SDL.SDL_Color WhiteTransparent = new SDL.SDL_Color { r = 255, g = 255, b = 255, a = SEMITRANSPARENT };


    // Color scheme definition - organized by SchemeColor enum order for clarity
    private static readonly SDL.SDL_Color[] LightModeScheme = BuildLightModeScheme();
    private static readonly SDL.SDL_Color[] DarkModeScheme = BuildDarkModeScheme();

    private static SDL.SDL_Color[] BuildLightModeScheme() {
        // Automatically determine array size from the largest enum value
        var maxEnumValue = Enum.GetValues<SchemeColor>().Max();
        SDL.SDL_Color[] colors = new SDL.SDL_Color[(int)maxEnumValue + 1];

        // Local helper function to set colors cleanly
        void setColor(SchemeColor schemeColor, SDL.SDL_Color color) => colors[(int)schemeColor] = color;

        // Special colors (SchemeColor.None through SchemeColor.Reserved1)
        setColor(SchemeColor.None, default);
        setColor(SchemeColor.TextSelection, new SDL.SDL_Color { b = 255, g = 128, a = 60 });
        setColor(SchemeColor.Link, ColorFromHex(0x0645AD));
        setColor(SchemeColor.Reserved1, ColorFromHex(0x1b5e20));

        // Pure colors (always the same regardless of theme)
        setColor(SchemeColor.PureBackground, White);
        setColor(SchemeColor.PureForeground, Black);
        setColor(SchemeColor.Source, White);
        setColor(SchemeColor.SourceFaint, WhiteTransparent);

        // Background group - main UI background colors
        setColor(SchemeColor.Background, ColorFromHex(0xf4f4f4));        // Light grey background
        setColor(SchemeColor.BackgroundAlt, White);                      // White alternative
        setColor(SchemeColor.BackgroundText, Black);                     // Black text on background
        setColor(SchemeColor.BackgroundTextFaint, BlackTransparent);     // Faded black text
        setColor(SchemeColor.BackgroundIcon, Black);                     // Black icons on background
        setColor(SchemeColor.BackgroundIconAlt, ColorFromHex(0x666666)); // Grey icons on background

        // Primary group - main accent colors (cyan/teal)
        setColor(SchemeColor.Primary, ColorFromHex(0x26c6da));           // Light cyan
        setColor(SchemeColor.PrimaryAlt, ColorFromHex(0x0095a8));        // Darker cyan
        setColor(SchemeColor.PrimaryText, Black);                        // Black text on primary
        setColor(SchemeColor.PrimaryTextFaint, BlackTransparent);        // Faded black text
        setColor(SchemeColor.PrimaryIcon, ColorFromHex(0x26c6da));       // Cyan icons
        setColor(SchemeColor.PrimaryIconAlt, ColorFromHex(0x0095a8));    // Darker cyan icons

        // Secondary group - warning/attention colors (orange)
        setColor(SchemeColor.Secondary, ColorFromHex(0xff9800));         // Orange - used for solver issues
        setColor(SchemeColor.SecondaryAlt, ColorFromHex(0xc66900));      // Darker orange
        setColor(SchemeColor.SecondaryText, Black);                      // Black text on secondary
        setColor(SchemeColor.SecondaryTextFaint, BlackTransparent);      // Faded black text
        setColor(SchemeColor.SecondaryIcon, ColorFromHex(0xff9800));     // Orange icons
        setColor(SchemeColor.SecondaryIconAlt, ColorFromHex(0xc66900));  // Darker orange icons

        // Error group - critical error colors (red)
        setColor(SchemeColor.Error, ColorFromHex(0xbf360c));             // Bright red - critical issues
        setColor(SchemeColor.ErrorAlt, ColorFromHex(0x870000));          // Dark red - deadlock/overproduction
        setColor(SchemeColor.ErrorText, White);                          // White text on error
        setColor(SchemeColor.ErrorTextFaint, WhiteTransparent);          // Faded white text
        setColor(SchemeColor.ErrorIcon, ColorFromHex(0xf44336));         // Bright red icons
        setColor(SchemeColor.ErrorIconAlt, ColorFromHex(0xd32f2f));      // Darker red icons

        // Grey group - neutral/disabled colors
        setColor(SchemeColor.Grey, ColorFromHex(0xe4e4e4));              // Light grey
        setColor(SchemeColor.GreyAlt, ColorFromHex(0xc4c4c4));           // Medium grey
        setColor(SchemeColor.GreyText, Black);                           // Black text on grey
        setColor(SchemeColor.GreyTextFaint, BlackTransparent);           // Faded black text
        setColor(SchemeColor.GreyIcon, ColorFromHex(0x757575));          // Medium grey icons
        setColor(SchemeColor.GreyIconAlt, ColorFromHex(0x616161));       // Darker grey icons

        // Magenta group - overproduction indication
        setColor(SchemeColor.Magenta, ColorFromHex(0xbd33a4));           // Magenta - overproduction
        setColor(SchemeColor.MagentaAlt, ColorFromHex(0x8b008b));        // Dark magenta
        setColor(SchemeColor.MagentaText, Black);                        // Black text on magenta
        setColor(SchemeColor.MagentaTextFaint, BlackTransparent);        // Faded black text
        setColor(SchemeColor.MagentaIcon, ColorFromHex(0xe91e63));       // Bright magenta icons
        setColor(SchemeColor.MagentaIconAlt, ColorFromHex(0xc2185b));    // Darker magenta icons

        // Green group - success/positive colors
        setColor(SchemeColor.Green, ColorFromHex(0x6abf69));             // Light green
        setColor(SchemeColor.GreenAlt, ColorFromHex(0x388e3c));          // Dark green
        setColor(SchemeColor.GreenText, Black);                          // Black text on green
        setColor(SchemeColor.GreenTextFaint, BlackTransparent);          // Faded black text
        setColor(SchemeColor.GreenIcon, ColorFromHex(0x4caf50));         // Bright green for icons
        setColor(SchemeColor.GreenIconAlt, ColorFromHex(0x388e3c));      // Darker green for icons

        // Warning group - for warning icons like "!" triangle
        setColor(SchemeColor.Warning, ColorFromHex(0xff9800));           // Orange background for warnings
        setColor(SchemeColor.WarningAlt, ColorFromHex(0xc66900));        // Darker orange
        setColor(SchemeColor.WarningText, Black);                        // Black text on warning
        setColor(SchemeColor.WarningTextFaint, BlackTransparent);        // Faded black text
        setColor(SchemeColor.WarningIcon, ColorFromHex(0xff9800));       // Bright orange for warning icons
        setColor(SchemeColor.WarningIconAlt, ColorFromHex(0xf57c00));    // Darker orange for warning icons

        // Tagged row colors - for row highlighting/categorization
        // Green tag
        setColor(SchemeColor.TagColorGreen, ColorFromHex(0xe8ffe8));
        setColor(SchemeColor.TagColorGreenAlt, ColorFromHex(0xefffef));
        setColor(SchemeColor.TagColorGreenText, ColorFromHex(0x56ad65));
        setColor(SchemeColor.TagColorGreenTextFaint, ColorFromHex(0x0));
        setColor(SchemeColor.TagColorGreenIcon, ColorFromHex(0x4caf50));        // Bright green for icons
        setColor(SchemeColor.TagColorGreenIconAlt, ColorFromHex(0x388e3c));     // Darker green for icons

        // Yellow tag
        setColor(SchemeColor.TagColorYellow, ColorFromHex(0xffffe8));
        setColor(SchemeColor.TagColorYellowAlt, ColorFromHex(0xffffef));
        setColor(SchemeColor.TagColorYellowText, ColorFromHex(0x8c8756));
        setColor(SchemeColor.TagColorYellowTextFaint, ColorFromHex(0x0));
        setColor(SchemeColor.TagColorYellowIcon, ColorFromHex(0xffeb3b));       // Bright yellow for icons
        setColor(SchemeColor.TagColorYellowIconAlt, ColorFromHex(0xfbc02d));    // Darker yellow for icons

        // Red tag
        setColor(SchemeColor.TagColorRed, ColorFromHex(0xffe8e8));
        setColor(SchemeColor.TagColorRedAlt, ColorFromHex(0xffefef));
        setColor(SchemeColor.TagColorRedText, ColorFromHex(0xaa5555));
        setColor(SchemeColor.TagColorRedTextFaint, ColorFromHex(0x0));
        setColor(SchemeColor.TagColorRedIcon, ColorFromHex(0xf44336));          // Bright red for icons
        setColor(SchemeColor.TagColorRedIconAlt, ColorFromHex(0xd32f2f));       // Darker red for icons

        // Blue tag
        setColor(SchemeColor.TagColorBlue, ColorFromHex(0xe8efff));
        setColor(SchemeColor.TagColorBlueAlt, ColorFromHex(0xeff4ff));
        setColor(SchemeColor.TagColorBlueText, ColorFromHex(0x526ea5));
        setColor(SchemeColor.TagColorBlueTextFaint, ColorFromHex(0x0));
        setColor(SchemeColor.TagColorBlueIcon, ColorFromHex(0x2196f3));         // Bright blue for icons
        setColor(SchemeColor.TagColorBlueIconAlt, ColorFromHex(0x1976d2));      // Darker blue for icons

        // Banners (text: BackgroundText on the light ones, PureForeground on the strong ones)
        setColor(SchemeColor.BannerRed, ColorFromHex(0xffcccc));
        setColor(SchemeColor.BannerOrange, ColorFromHex(0xffd8a0));
        setColor(SchemeColor.BannerGreen, ColorFromHex(0xbfe8bf));
        setColor(SchemeColor.BannerGreenStrong, ColorFromHex(0x6abf69));
        setColor(SchemeColor.BannerOrangeStrong, ColorFromHex(0xff9800));
        setColor(SchemeColor.BannerYellow, ColorFromHex(0xfff0a0));
        setColor(SchemeColor.BannerYellowStrong, ColorFromHex(0xd4b000));
        setColor(SchemeColor.BannerGrey, ColorFromHex(0xc4c4c4));
        setColor(SchemeColor.BannerGreyStrong, ColorFromHex(0x8a8a8a));

        return colors;
    }

    private static SDL.SDL_Color[] BuildDarkModeScheme() {
        // Automatically determine array size from the largest enum value
        var maxEnumValue = Enum.GetValues<SchemeColor>().Max();
        SDL.SDL_Color[] colors = new SDL.SDL_Color[(int)maxEnumValue + 1];

        // Local helper function to set colors cleanly
        void setColor(SchemeColor schemeColor, SDL.SDL_Color color) => colors[(int)schemeColor] = color;

        // Special colors (SchemeColor.None through SchemeColor.Reserved1)
        setColor(SchemeColor.None, default);
        setColor(SchemeColor.TextSelection, new SDL.SDL_Color { b = 255, g = 128, a = 120 });
        setColor(SchemeColor.Link, ColorFromHex(0xff9800));
        setColor(SchemeColor.Reserved1, ColorFromHex(0x1b5e20));

        // Pure colors (always the same regardless of theme)
        setColor(SchemeColor.PureBackground, Black);
        setColor(SchemeColor.PureForeground, White);
        setColor(SchemeColor.Source, White);
        setColor(SchemeColor.SourceFaint, WhiteTransparent);

        // Background group - main UI background colors
        setColor(SchemeColor.Background, ColorFromHex(0x141414));        // Dark grey background
        setColor(SchemeColor.BackgroundAlt, Black);                      // Black alternative
        setColor(SchemeColor.BackgroundText, White);                     // White text on background
        setColor(SchemeColor.BackgroundTextFaint, WhiteTransparent);     // Faded white text
        setColor(SchemeColor.BackgroundIcon, White);                     // White icons on dark background
        setColor(SchemeColor.BackgroundIconAlt, ColorFromHex(0xcccccc)); // Light grey icons on dark background

        // Primary group - main accent colors (cyan/teal)
        setColor(SchemeColor.Primary, ColorFromHex(0x006978));           // Dark cyan
        setColor(SchemeColor.PrimaryAlt, ColorFromHex(0x0097a7));        // Lighter cyan
        setColor(SchemeColor.PrimaryText, White);                        // White text on primary
        setColor(SchemeColor.PrimaryTextFaint, WhiteTransparent);        // Faded white text
        setColor(SchemeColor.PrimaryIcon, ColorFromHex(0x4dd0e1));       // Bright cyan icons for dark mode
        setColor(SchemeColor.PrimaryIconAlt, ColorFromHex(0x26c6da));    // Lighter cyan icons for dark mode

        // Secondary group - warning/attention colors (orange)
        setColor(SchemeColor.Secondary, ColorFromHex(0x5b2800));         // Dark orange - used for solver issues
        setColor(SchemeColor.SecondaryAlt, ColorFromHex(0x8c5100));      // Lighter orange
        setColor(SchemeColor.SecondaryText, White);                      // White text on secondary
        setColor(SchemeColor.SecondaryTextFaint, WhiteTransparent);      // Faded white text
        setColor(SchemeColor.SecondaryIcon, ColorFromHex(0xff9800));     // Bright orange icons for dark mode
        setColor(SchemeColor.SecondaryIconAlt, ColorFromHex(0xffa726));  // Lighter orange icons for dark mode

        // Error group - critical error colors (red)
        setColor(SchemeColor.Error, ColorFromHex(0xbf360c));             // Bright red - critical issues
        setColor(SchemeColor.ErrorAlt, ColorFromHex(0x870000));          // Dark red - deadlock/overproduction
        setColor(SchemeColor.ErrorText, White);                          // White text on error
        setColor(SchemeColor.ErrorTextFaint, WhiteTransparent);          // Faded white text
        setColor(SchemeColor.ErrorIcon, ColorFromHex(0xef5350));         // Bright red icons for dark mode
        setColor(SchemeColor.ErrorIconAlt, ColorFromHex(0xf44336));      // Lighter red icons for dark mode

        // Grey group - neutral/disabled colors
        setColor(SchemeColor.Grey, ColorFromHex(0x343434));              // Dark grey
        setColor(SchemeColor.GreyAlt, ColorFromHex(0x545454));           // Lighter grey
        setColor(SchemeColor.GreyText, White);                           // White text on grey
        setColor(SchemeColor.GreyTextFaint, WhiteTransparent);           // Faded white text
        setColor(SchemeColor.GreyIcon, ColorFromHex(0xbdbdbd));          // Light grey icons for dark mode
        setColor(SchemeColor.GreyIconAlt, ColorFromHex(0x9e9e9e));       // Medium grey icons for dark mode

        // Magenta group - overproduction indication
        setColor(SchemeColor.Magenta, ColorFromHex(0x8b008b));           // Dark magenta - overproduction
        setColor(SchemeColor.MagentaAlt, ColorFromHex(0xbd33a4));        // Light magenta
        setColor(SchemeColor.MagentaText, Black);                        // Black text on magenta
        setColor(SchemeColor.MagentaTextFaint, BlackTransparent);        // Faded black text
        setColor(SchemeColor.MagentaIcon, ColorFromHex(0xf06292));       // Bright magenta icons for dark mode
        setColor(SchemeColor.MagentaIconAlt, ColorFromHex(0xe91e63));    // Lighter magenta icons for dark mode

        // Green group - success/positive colors
        setColor(SchemeColor.Green, ColorFromHex(0x00600f));             // Dark green
        setColor(SchemeColor.GreenAlt, ColorFromHex(0x00701a));          // Lighter green
        setColor(SchemeColor.GreenText, Black);                          // Black text on green
        setColor(SchemeColor.GreenTextFaint, BlackTransparent);          // Faded black text
        setColor(SchemeColor.GreenIcon, ColorFromHex(0x66bb6a));         // Bright green for dark mode icons
        setColor(SchemeColor.GreenIconAlt, ColorFromHex(0x4caf50));      // Lighter green for dark mode icons

        // Warning group - for warning icons like "!" triangle
        setColor(SchemeColor.Warning, ColorFromHex(0x5b2800));           // Dark orange background for warnings
        setColor(SchemeColor.WarningAlt, ColorFromHex(0x8c5100));        // Lighter orange
        setColor(SchemeColor.WarningText, White);                        // White text on warning
        setColor(SchemeColor.WarningTextFaint, WhiteTransparent);        // Faded white text
        setColor(SchemeColor.WarningIcon, ColorFromHex(0xf36a00));       // Bright orange for warning icons in dark mode
        setColor(SchemeColor.WarningIconAlt, ColorFromHex(0xff9300));    // Lighter orange for warning icons in dark mode

        // Tagged row colors - for row highlighting/categorization
        // Green tag
        setColor(SchemeColor.TagColorGreen, ColorFromHex(0x0d261f));
        setColor(SchemeColor.TagColorGreenAlt, ColorFromHex(0x050f0c));
        // setColor(SchemeColor.TagColorGreenText, ColorFromHex(0x226355));
        setColor(SchemeColor.TagColorGreenText, MutedGrey);
        setColor(SchemeColor.TagColorGreenTextFaint, ColorFromHex(0x0));
        setColor(SchemeColor.TagColorGreenIcon, ColorFromHex(0x66bb6a));        // Bright green for dark mode icons
        setColor(SchemeColor.TagColorGreenIconAlt, ColorFromHex(0x4caf50));     // Lighter green for dark mode icons

        // Yellow tag
        setColor(SchemeColor.TagColorYellow, ColorFromHex(0x28260b));
        setColor(SchemeColor.TagColorYellowAlt, ColorFromHex(0x191807));
        // setColor(SchemeColor.TagColorYellowText, ColorFromHex(0x5b582a));
        setColor(SchemeColor.TagColorYellowText, MutedGrey);
        setColor(SchemeColor.TagColorYellowTextFaint, ColorFromHex(0x0));
        setColor(SchemeColor.TagColorYellowIcon, ColorFromHex(0xffee58));       // Bright yellow for dark mode icons
        setColor(SchemeColor.TagColorYellowIconAlt, ColorFromHex(0xffeb3b));    // Lighter yellow for dark mode icons

        // Red tag
        setColor(SchemeColor.TagColorRed, ColorFromHex(0x270c0c));
        setColor(SchemeColor.TagColorRedAlt, ColorFromHex(0x190808));
        // setColor(SchemeColor.TagColorRedText, ColorFromHex(0x922626));
        setColor(SchemeColor.TagColorRedText, MutedGrey);
        setColor(SchemeColor.TagColorRedTextFaint, ColorFromHex(0x0));
        setColor(SchemeColor.TagColorRedIcon, ColorFromHex(0xef5350));          // Bright red for dark mode icons
        setColor(SchemeColor.TagColorRedIconAlt, ColorFromHex(0xf44336));       // Lighter red for dark mode icons

        // Blue tag
        setColor(SchemeColor.TagColorBlue, ColorFromHex(0x0c0c27));
        setColor(SchemeColor.TagColorBlueAlt, ColorFromHex(0x080819));
        // setColor(SchemeColor.TagColorBlueText, ColorFromHex(0x2626ab));
        setColor(SchemeColor.TagColorBlueText, MutedGrey);
        setColor(SchemeColor.TagColorBlueTextFaint, ColorFromHex(0x0));
        setColor(SchemeColor.TagColorBlueIcon, ColorFromHex(0x42a5f5));         // Bright blue for dark mode icons
        setColor(SchemeColor.TagColorBlueIconAlt, ColorFromHex(0x2196f3));      // Lighter blue for dark mode icons

        // Banners (text: BackgroundText on the light ones, PureForeground on the strong ones)
        setColor(SchemeColor.BannerRed, ColorFromHex(0x5e2020));
        setColor(SchemeColor.BannerOrange, ColorFromHex(0x5e3c12));
        setColor(SchemeColor.BannerGreen, ColorFromHex(0x2a5232));
        setColor(SchemeColor.BannerGreenStrong, ColorFromHex(0x2e7d32));
        setColor(SchemeColor.BannerOrangeStrong, ColorFromHex(0xa85a00));
        setColor(SchemeColor.BannerYellow, ColorFromHex(0x544a16));
        setColor(SchemeColor.BannerYellowStrong, ColorFromHex(0x8c7600));
        setColor(SchemeColor.BannerGrey, ColorFromHex(0x484848));
        setColor(SchemeColor.BannerGreyStrong, ColorFromHex(0x6a6a6a));

        return colors;
    }

    private static SDL.SDL_Color[] SchemeColors = LightModeScheme;

    public static void SetColorScheme(bool darkMode) {
        RenderingUtils.darkMode = darkMode;
        SchemeColors = darkMode ? DarkModeScheme : LightModeScheme;
        Ui.ColorSchemeChanged();
        byte col = darkMode ? (byte)0 : (byte)255;
        _ = SDL.SDL_SetSurfaceColorMod(CircleSurface, col, col, col);
    }

    public static SDL.SDL_Color ToSdlColor(this SchemeColor color) => SchemeColors[(int)color];

    public static SDL.SDL_Color ToSdlColor(this (SchemeColor color, bool drawTransparent) color) {
        if (color.drawTransparent) {
            return SchemeColors[(int)color.color] with { a = SEMITRANSPARENT };
        }
        return SchemeColors[(int)color.color];
    }

    public static unsafe ref SDL.SDL_Surface AsSdlSurface(IntPtr ptr) => ref Unsafe.AsRef<SDL.SDL_Surface>((void*)ptr);

    public static readonly IntPtr CircleSurface;
    private static readonly SDL.SDL_Rect CircleTopLeft, CircleTopRight, CircleBottomLeft, CircleBottomRight, CircleTop, CircleBottom, CircleLeft, CircleRight;
    public static bool darkMode { get; private set; }

    static unsafe RenderingUtils() {
        nint surfacePtr = SDL.SDL_CreateRGBSurfaceWithFormat(0, 32, 32, 0, SDL.SDL_PIXELFORMAT_RGBA8888);
        ref var surface = ref AsSdlSurface(surfacePtr);

        const int circleSize = 32;
        const float center = (circleSize - 1) / 2f;

        uint* pixels = (uint*)surface.pixels;

        for (int x = 0; x < 32; x++) {
            for (int y = 0; y < 32; y++) {
                float dx = (center - x) / center;
                float dy = (center - y) / center;
                float distance = MathF.Sqrt((dx * dx) + (dy * dy));
                *pixels++ = 0xFFFFFF00 | (distance >= 1f ? 0 : (uint)MathUtils.Round(38 * (1f - distance)));
            }
        }

        const int halfCircle = (circleSize / 2) - 1;
        const int halfStride = circleSize - halfCircle;

        CircleTopLeft = new SDL.SDL_Rect { x = 0, y = 0, w = halfCircle, h = halfCircle };
        CircleTopRight = new SDL.SDL_Rect { x = halfStride, y = 0, w = halfCircle, h = halfCircle };
        CircleBottomLeft = new SDL.SDL_Rect { x = 0, y = halfStride, w = halfCircle, h = halfCircle };
        CircleBottomRight = new SDL.SDL_Rect { x = halfStride, y = halfStride, w = halfCircle, h = halfCircle };
        CircleTop = new SDL.SDL_Rect { x = halfCircle, y = 0, w = 2, h = halfCircle };
        CircleBottom = new SDL.SDL_Rect { x = halfCircle, y = halfStride, w = 2, h = halfCircle };
        CircleLeft = new SDL.SDL_Rect { x = 0, y = halfCircle, w = halfCircle, h = 2 };
        CircleRight = new SDL.SDL_Rect { x = halfStride, y = halfCircle, w = halfCircle, h = 2 };
        CircleSurface = surfacePtr;
        _ = SDL.SDL_SetSurfaceColorMod(CircleSurface, 0, 0, 0);
    }

    public struct BlitMapping(SDL.SDL_Rect texture, SDL.SDL_Rect position) {
        public SDL.SDL_Rect position = position;
        public SDL.SDL_Rect texture = texture;
    }

    public static void GetBorderParameters(float unitsToPixels, RectangleBorder border, out int top, out int side, out int bottom) {
        if (border == RectangleBorder.Full) {
            top = MathUtils.Round(unitsToPixels * 0.5f);
            side = MathUtils.Round(unitsToPixels);
            bottom = MathUtils.Round(unitsToPixels * 2f);
        }
        else {
            top = MathUtils.Round(unitsToPixels * 0.2f);
            side = MathUtils.Round(unitsToPixels * 0.3f);
            bottom = MathUtils.Round(unitsToPixels * 0.5f);
        }
    }

    public static void GetBorderBatch(SDL.SDL_Rect position, int shadowTop, int shadowSide, int shadowBottom, [NotNull] ref BlitMapping[]? result) {
        if (result == null || result.Length != 8) {
            Array.Resize(ref result, 8);
        }

        SDL.SDL_Rect rect = new SDL.SDL_Rect { h = shadowTop, x = position.x - shadowSide, y = position.y - shadowTop, w = shadowSide };
        result[0] = new BlitMapping(CircleTopLeft, rect);
        rect.x = position.x;
        rect.w = position.w;
        result[1] = new BlitMapping(CircleTop, rect);
        rect.x += rect.w;
        rect.w = shadowSide;
        result[2] = new BlitMapping(CircleTopRight, rect);
        rect.y = position.y;
        rect.h = position.h;
        result[3] = new BlitMapping(CircleRight, rect);
        rect.y += rect.h;
        rect.h = shadowBottom;
        result[4] = new BlitMapping(CircleBottomRight, rect);
        rect.x = position.x;
        rect.w = position.w;
        result[5] = new BlitMapping(CircleBottom, rect);
        rect.x -= shadowSide;
        rect.w = shadowSide;
        result[6] = new BlitMapping(CircleBottomLeft, rect);
        rect.y = position.y;
        rect.h = position.h;
        result[7] = new BlitMapping(CircleLeft, rect);
    }
}
