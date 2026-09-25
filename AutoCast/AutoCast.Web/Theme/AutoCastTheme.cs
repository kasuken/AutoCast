namespace AutoCast.Web.Theme;

using MudBlazor;

/// <summary>
/// Provides the custom AutoCast theme configuration for MudBlazor.
/// Implements a high-tech broadcast operations &amp; cinematic command deck aesthetic.
/// </summary>
public static class AutoCastTheme
{
    /// <summary>
    /// Creates the customized MudTheme instance configured with AutoCast brand colors,
    /// typography, and layout properties.
    /// </summary>
    /// <returns>A configured <see cref="MudTheme"/> instance.</returns>
    public static MudTheme CreateTheme()
    {
        return new MudTheme
        {
            PaletteDark = new PaletteDark
            {
                Primary = "#00B4FA",
                PrimaryContrastText = "#040914",
                Secondary = "#3B5BFA",
                SecondaryContrastText = "#FFFFFF",
                Tertiary = "#8B5CF6",
                TertiaryContrastText = "#FFFFFF",
                AppbarBackground = "#080B11",
                AppbarText = "#F8FAFC",
                Background = "#080B11",
                BackgroundGray = "#0D131F",
                Surface = "#0F1626",
                DrawerBackground = "#0A0E17",
                DrawerText = "#E2E8F0",
                DrawerIcon = "#00B4FA",
                TextPrimary = "#F8FAFC",
                TextSecondary = "#94A3B8",
                TextDisabled = "#475569",
                ActionDefault = "#94A3B8",
                ActionDisabled = "#475569",
                ActionDisabledBackground = "#1E293B",
                Divider = "rgba(148, 163, 184, 0.14)",
                DividerLight = "rgba(148, 163, 184, 0.07)",
                TableLines = "rgba(148, 163, 184, 0.08)",
                TableStriped = "rgba(255, 255, 255, 0.02)",
                TableHover = "rgba(0, 180, 250, 0.05)",
                LinesDefault = "rgba(148, 163, 184, 0.15)",
                LinesInputs = "rgba(148, 163, 184, 0.25)",
                Success = "#10B981",
                Warning = "#F59E0B",
                Error = "#EF4444",
                Info = "#00B4FA"
            },
            PaletteLight = new PaletteLight
            {
                Primary = "#0088CC",
                Secondary = "#2545D8",
                Tertiary = "#7C3AED",
                AppbarBackground = "#FFFFFF",
                AppbarText = "#0F172A",
                Background = "#F8FAFC",
                BackgroundGray = "#F1F5F9",
                Surface = "#FFFFFF",
                DrawerBackground = "#FFFFFF",
                DrawerText = "#1E293B",
                DrawerIcon = "#0088CC",
                TextPrimary = "#0F172A",
                TextSecondary = "#475569",
                TextDisabled = "#94A3B8",
                Divider = "rgba(0, 0, 0, 0.08)",
                Success = "#059669",
                Warning = "#D97706",
                Error = "#DC2626",
                Info = "#0284C7"
            },
            LayoutProperties = new LayoutProperties
            {
                DefaultBorderRadius = "8px",
                AppbarHeight = "64px"
            },
            Typography = new Typography
            {
                Default = new DefaultTypography
                {
                    FontFamily = ["Sora", "-apple-system", "BlinkMacSystemFont", "Segoe UI", "sans-serif"],
                    FontSize = "0.875rem",
                    FontWeight = "400",
                    LineHeight = "1.5"
                },
                H1 = new H1Typography
                {
                    FontFamily = ["Syne", "Sora", "sans-serif"],
                    FontSize = "2.25rem",
                    FontWeight = "800",
                    LineHeight = "1.2"
                },
                H2 = new H2Typography
                {
                    FontFamily = ["Syne", "Sora", "sans-serif"],
                    FontSize = "1.875rem",
                    FontWeight = "700",
                    LineHeight = "1.25"
                },
                H3 = new H3Typography
                {
                    FontFamily = ["Syne", "Sora", "sans-serif"],
                    FontSize = "1.5rem",
                    FontWeight = "700",
                    LineHeight = "1.3"
                },
                H4 = new H4Typography
                {
                    FontFamily = ["Sora", "sans-serif"],
                    FontSize = "1.25rem",
                    FontWeight = "700",
                    LineHeight = "1.35"
                },
                H5 = new H5Typography
                {
                    FontFamily = ["Sora", "sans-serif"],
                    FontSize = "1.125rem",
                    FontWeight = "600",
                    LineHeight = "1.4"
                },
                H6 = new H6Typography
                {
                    FontFamily = ["Sora", "sans-serif"],
                    FontSize = "1rem",
                    FontWeight = "600",
                    LineHeight = "1.4"
                },
                Body1 = new Body1Typography
                {
                    FontFamily = ["Sora", "sans-serif"],
                    FontSize = "0.9375rem",
                    FontWeight = "400",
                    LineHeight = "1.5"
                },
                Body2 = new Body2Typography
                {
                    FontFamily = ["Sora", "sans-serif"],
                    FontSize = "0.8125rem",
                    FontWeight = "400",
                    LineHeight = "1.4"
                },
                Button = new ButtonTypography
                {
                    FontFamily = ["Sora", "sans-serif"],
                    FontSize = "0.875rem",
                    FontWeight = "600",
                    LineHeight = "1.5",
                    TextTransform = "none"
                },
                Caption = new CaptionTypography
                {
                    FontFamily = ["Sora", "sans-serif"],
                    FontSize = "0.75rem",
                    FontWeight = "400",
                    LineHeight = "1.3"
                }
            }
        };
    }
}
