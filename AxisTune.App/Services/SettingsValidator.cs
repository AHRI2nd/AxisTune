using AxisTune.App.Localization;

namespace AxisTune.App.Services;

public static class SettingsValidator
{
    public const int CurrentSchemaVersion = 1;
    public const double MinimumWindowWidth = 740;
    public const double MinimumWindowHeight = 470;
    public const double MaximumWindowWidth = 7680;
    public const double MaximumWindowHeight = 4320;

    public static SettingsValidationResult ValidateAndNormalize(AppSettings? settings)
    {
        if (settings is null)
            return new(new AppSettings { SchemaVersion = CurrentSchemaVersion }, true, "Settings document was null.");

        bool modified = false;
        settings.SchemaVersion = CurrentSchemaVersion;
        if (!Enum.IsDefined(settings.Language)) { settings.Language = AppLanguage.Korean; modified = true; }
        if (settings.LastTab is < 0 or > 3) { settings.LastTab = 0; modified = true; }
        if (!IsValidDimension(settings.WindowWidth, MinimumWindowWidth, MaximumWindowWidth)) { settings.WindowWidth = null; modified = true; }
        if (!IsValidDimension(settings.WindowHeight, MinimumWindowHeight, MaximumWindowHeight)) { settings.WindowHeight = null; modified = true; }
        if (settings.LastDeviceInstanceId == 0) { settings.LastDeviceInstanceId = null; modified = true; }
        if (settings.LastDeviceName?.Length > 256) { settings.LastDeviceName = null; modified = true; }
        if (settings.LastDevicePath?.Length > 4096) { settings.LastDevicePath = null; modified = true; }
        return new(settings, modified);
    }

    private static bool IsValidDimension(double? value, double minimum, double maximum)
        => value is null || (double.IsFinite(value.Value) && value.Value >= minimum && value.Value <= maximum);
}
