using AxisTune.Core.Axis;
using AxisTune.Core.Controls;
using AxisTune.Core.Curves;
using AxisTune.Core.Profiles;

namespace AxisTune.App.Services;

public static class ProfileValidator
{
    public const int CurrentSchemaVersion = 2;
    public const int MaximumProfiles = 128;
    public const int MaximumCurvePoints = 256;
    public const int MaximumMappingEntries = 1024;

    public static ProfileValidationResult ValidateAndNormalize(ProfileDocumentDto? document)
    {
        bool modified = false;
        if (document is null)
            return new(ProfileSerializer.CreateDefaultDocument(), true, "Profile document was null.");

        document.SchemaVersion = CurrentSchemaVersion;
        var profiles = document.Profiles;
        if (profiles is null)
        {
            profiles = [];
            modified = true;
        }
        if (profiles.Count > MaximumProfiles)
            return new(ProfileSerializer.CreateDefaultDocument(), true, $"Profile count exceeded {MaximumProfiles}.");

        var validProfiles = new List<NamedProfileDto>(profiles.Count);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in profiles)
        {
            if (profile is null)
            {
                modified = true;
                continue;
            }

            if (string.IsNullOrWhiteSpace(profile.Id) || !ids.Add(profile.Id))
            {
                profile.Id = Guid.NewGuid().ToString("N");
                ids.Add(profile.Id);
                modified = true;
            }
            if (string.IsNullOrWhiteSpace(profile.Name))
            {
                profile.Name = "프로파일";
                modified = true;
            }
            else if (profile.Name.Length > 128)
            {
                profile.Name = profile.Name[..128];
                modified = true;
            }

            NormalizeAxes(profile, ref modified);
            NormalizeMapping(profile, ref modified);
            validProfiles.Add(profile);
        }

        if (validProfiles.Count == 0)
        {
            var fallback = ProfileSerializer.CreateDefaultDocument();
            return new(fallback, true, "No usable profiles were present.");
        }

        document.Profiles = validProfiles;
        if (!validProfiles.Any(p => string.Equals(p.Id, document.ActiveProfileId, StringComparison.OrdinalIgnoreCase)))
        {
            document.ActiveProfileId = validProfiles[0].Id;
            modified = true;
        }
        return new(document, modified);
    }

    private static void NormalizeAxes(NamedProfileDto profile, ref bool modified)
    {
        if (profile.Axes is null)
        {
            profile.Axes = ProfileSerializer.CreateDefault();
            modified = true;
        }
        var axes = profile.Axes.Axes;
        if (axes is null)
        {
            profile.Axes = ProfileSerializer.CreateDefault();
            axes = profile.Axes.Axes;
            modified = true;
        }

        var defaults = ProfileSerializer.CreateDefault();
        var normalized = new List<AxisConfigDto>(AxisChannelInfo.Count);
        for (int i = 0; i < AxisChannelInfo.Count; i++)
        {
            AxisConfigDto? axis = i < axes.Count ? axes[i] : null;
            if (axis is null)
            {
                normalized.Add(defaults.Axes[i]);
                modified = true;
                continue;
            }

            bool axisChanged = false;
            if (!Enum.IsDefined(axis.Kind))
            {
                axis.Kind = defaults.Axes[i].Kind;
                axisChanged = true;
            }
            if (!float.IsFinite(axis.InputMin) || !float.IsFinite(axis.InputMax) || axis.InputMin < 0 || axis.InputMax > 1 || axis.InputMax - axis.InputMin < AxisConfig.MinimumSpan)
            {
                axis.InputMin = defaults.Axes[i].InputMin;
                axis.InputMax = defaults.Axes[i].InputMax;
                axisChanged = true;
            }
            if (!float.IsFinite(axis.InnerDeadzone) || axis.InnerDeadzone < 0 || axis.InnerDeadzone >= 1)
            {
                axis.InnerDeadzone = 0;
                axisChanged = true;
            }
            if (!float.IsFinite(axis.OuterDeadzone) || axis.OuterDeadzone < 0 || axis.OuterDeadzone >= 1)
            {
                axis.OuterDeadzone = 0;
                axisChanged = true;
            }
            if (axis.InnerDeadzone + axis.OuterDeadzone > 0.999f)
            {
                axis.InnerDeadzone = 0;
                axis.OuterDeadzone = 0;
                axisChanged = true;
            }
            if (NormalizeCurve(axis, defaults.Axes[i].Curve)) axisChanged = true;
            if (axisChanged) modified = true;
            normalized.Add(axis);
        }
        if (axes.Count != AxisChannelInfo.Count)
            modified = true;
        profile.Axes.Axes = normalized;
    }

    private static bool NormalizeCurve(AxisConfigDto axis, CurveDto fallback)
    {
        var curve = axis.Curve;
        if (curve?.Points is null || curve.Points.Count < 2 || !Enum.IsDefined(curve.Interpolation))
        {
            axis.Curve = fallback;
            return true;
        }

        if (curve.Points.Any(p => p is null || !float.IsFinite(p.X) || !float.IsFinite(p.Y)))
        {
            axis.Curve = fallback;
            return true;
        }

        bool modified = false;
        var points = curve.Points;
        if (points.Count > MaximumCurvePoints)
        {
            var bounded = points.Take(MaximumCurvePoints - 1).ToList();
            bounded.Add(points[^1]);
            curve.Points = points = bounded;
            modified = true;
        }

        foreach (var point in points)
        {
            float x = Math.Clamp(point.X, 0f, 1f);
            float y = Math.Clamp(point.Y, 0f, 1f);
            if (x != point.X || y != point.Y) modified = true;
            point.X = x;
            point.Y = y;
        }
        if (points[0].X != 0f || points[^1].X != 1f)
        {
            points[0].X = 0f;
            points[^1].X = 1f;
            modified = true;
        }
        for (int i = 1; i < points.Count; i++)
        {
            if (points[i].X - points[i - 1].X < CurveDefinition.MinimumPointGap)
            {
                axis.Curve = fallback;
                return true;
            }
        }
        return modified;
    }

    private static void NormalizeMapping(NamedProfileDto profile, ref bool modified)
    {
        var mapping = profile.Mapping;
        if (mapping is null) return;

        if (mapping.Buttons is null) { mapping.Buttons = []; modified = true; }
        if (mapping.Hats is null) { mapping.Hats = []; modified = true; }
        if (mapping.Axes is null) { mapping.Axes = []; modified = true; }

        var buttons = mapping.Buttons.Where(b => b is not null && b.PhysicalButton >= 0 && b.PhysicalButton < MaximumMappingEntries && Enum.IsDefined(b.Target)).Take(MaximumMappingEntries).ToList();
        var hats = mapping.Hats.Where(h => h is not null && h.Hat >= 0 && h.Hat < MaximumMappingEntries && IsValidHat(h.Direction) && Enum.IsDefined(h.Target)).Take(MaximumMappingEntries).ToList();
        var axes = mapping.Axes.Where(a => a is not null && a.PhysicalAxis >= 0 && a.PhysicalAxis < MaximumMappingEntries && Enum.IsDefined(a.Target)).Take(MaximumMappingEntries).ToList();
        foreach (var axis in axes)
        {
            if (!Enum.IsDefined(axis.Calibration))
            {
                axis.Calibration = RawAxisCalibrationMode.LegacySigned;
                modified = true;
            }
        }
        int remaining = MaximumMappingEntries;
        buttons = buttons.Take(remaining).ToList(); remaining -= buttons.Count;
        hats = hats.Take(remaining).ToList(); remaining -= hats.Count;
        axes = axes.Take(remaining).ToList();
        if (buttons.Count != mapping.Buttons.Count || hats.Count != mapping.Hats.Count || axes.Count != mapping.Axes.Count)
            modified = true;
        mapping.Buttons = buttons;
        mapping.Hats = hats;
        mapping.Axes = axes;
    }

    private static bool IsValidHat(HatDirection value)
        => value != 0 && (((byte)value & ~0x0F) == 0);
}
