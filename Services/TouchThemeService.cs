using System.Windows;

namespace DiceChaosDisplay.Services;

/// <summary>
/// Applies semantic Desktop vs. Touch-Friendly UI sizing tokens to WPF DynamicResources live
/// across all open studio windows, menus, sliders, tabs, and popups.
/// </summary>
public static class TouchThemeService
{
    public const string ControlMinHeightKey = "UiControlMinHeight";
    public const string MenuItemPaddingKey = "UiMenuItemPadding";
    public const string ButtonPaddingKey = "UiButtonPadding";
    public const string TabPaddingKey = "UiTabPadding";
    public const string SliderThumbSizeKey = "UiSliderThumbSize";
    public const string CheckBoxSizeKey = "UiCheckBoxSize";
    public const string ScrollBarSizeKey = "UiScrollBarSize";
    public const string ToolRailWidthKey = "UiToolRailWidth";
    public const string SwatchSizeKey = "UiSwatchSize";
    public const string Row0HeightKey = "UiRow0Height";
    public const string Row1HeightKey = "UiRow1Height";
    public const string StatusBarHeightKey = "UiStatusBarHeight";

    public static void ApplyTouchDensity(ResourceDictionary? resources, bool isTouchMode)
    {
        if (resources is null || resources.IsReadOnly) return;

        // Guard against parallel STA test threads touching an Application.Current created on another test thread
        if (Application.Current is { } app
            && ReferenceEquals(resources, app.Resources)
            && !app.Dispatcher.CheckAccess())
        {
            return;
        }

        if (isTouchMode)
        {
            resources[ControlMinHeightKey] = 40.0;
            resources[MenuItemPaddingKey] = new Thickness(14, 11, 14, 11);
            resources[ButtonPaddingKey] = new Thickness(12, 9, 12, 9);
            resources[TabPaddingKey] = new Thickness(13, 12, 13, 12);
            resources[SliderThumbSizeKey] = 26.0;
            resources[CheckBoxSizeKey] = 22.0;
            resources[ScrollBarSizeKey] = 16.0;
            resources[ToolRailWidthKey] = 84.0;
            resources[SwatchSizeKey] = 34.0;
            resources[Row0HeightKey] = 52.0;
            resources[Row1HeightKey] = 50.0;
            resources[StatusBarHeightKey] = 32.0;
        }
        else
        {
            resources[ControlMinHeightKey] = 28.0;
            resources[MenuItemPaddingKey] = new Thickness(10, 6, 10, 6);
            resources[ButtonPaddingKey] = new Thickness(10, 5, 10, 5);
            resources[TabPaddingKey] = new Thickness(10, 8, 10, 8);
            resources[SliderThumbSizeKey] = 15.0;
            resources[CheckBoxSizeKey] = 17.0;
            resources[ScrollBarSizeKey] = 9.0;
            resources[ToolRailWidthKey] = 70.0;
            resources[SwatchSizeKey] = 24.0;
            resources[Row0HeightKey] = 44.0;
            resources[Row1HeightKey] = 42.0;
            resources[StatusBarHeightKey] = 26.0;
        }
    }
}
