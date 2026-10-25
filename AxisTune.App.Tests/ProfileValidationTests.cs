using AxisTune.App.Localization;
using AxisTune.App.Services;
using AxisTune.Core.Profiles;

namespace AxisTune.App.Tests;

public sealed class ProfileValidationTests
{
    [Fact]
    public void NullProfileAndNestedCollections_AreNormalizedBeforeConversion()
    {
        var document = new ProfileDocumentDto
        {
            Profiles = [null!, new NamedProfileDto
            {
                Id = "duplicate",
                Axes = new ProfileDto { Axes = null! },
                Mapping = new ControllerMappingDto { Buttons = null!, Hats = null!, Axes = null! },
            }, new NamedProfileDto { Id = "duplicate" }],
        };

        var result = ProfileValidator.ValidateAndNormalize(document);

        Assert.True(result.WasModified);
        Assert.NotNull(result.Document.Profiles);
        Assert.Equal(2, result.Document.Profiles.Count);
        Assert.NotEqual(result.Document.Profiles[0].Id, result.Document.Profiles[1].Id);
        Assert.Equal(AxisTune.Core.Controls.AxisChannelInfo.Count, result.Document.Profiles[0].Axes.Axes.Count);
        var mapping = Assert.IsType<ControllerMappingDto>(result.Document.Profiles[0].Mapping);
        Assert.NotNull(mapping.Buttons);
        Assert.NotNull(mapping.Hats);
        Assert.NotNull(mapping.Axes);
        _ = ProfileSerializer.ToProfile(result.Document.Profiles[0].Axes);
        _ = ProfileSerializer.ToControllerMapping(result.Document.Profiles[0].Mapping);
    }

    [Fact]
    public void NullCurveAndNullPoints_AreReplacedWithSafeLinearCurve()
    {
        var document = ProfileSerializer.CreateDefaultDocument();
        document.Profiles[0].Axes.Axes[0].Curve = null!;
        document.Profiles[0].Axes.Axes[1].Curve = new CurveDto { Points = [null!] };

        var result = ProfileValidator.ValidateAndNormalize(document);

        Assert.True(result.WasModified);
        Assert.Equal(2, result.Document.Profiles[0].Axes.Axes[0].Curve.Points.Count);
        Assert.Equal(2, result.Document.Profiles[0].Axes.Axes[1].Curve.Points.Count);
        _ = ProfileSerializer.ToProfile(result.Document.Profiles[0].Axes);
    }

    [Fact]
    public void OversizedPointList_IsBoundedAndInvalidEnumsAreNormalized()
    {
        var document = ProfileSerializer.CreateDefaultDocument();
        var axis = document.Profiles[0].Axes.Axes[0];
        axis.Kind = (AxisTune.Core.Axis.AxisKind)99;
        axis.Curve.Interpolation = (AxisTune.Core.Curves.CurveInterpolation)99;
        axis.Curve.Points = Enumerable.Range(0, ProfileValidator.MaximumCurvePoints + 20)
            .Select(i => new CurvePointDto { X = (float)i / (ProfileValidator.MaximumCurvePoints + 19), Y = 0.5f })
            .ToList();

        var result = ProfileValidator.ValidateAndNormalize(document);

        Assert.True(result.WasModified);
        Assert.True(result.Document.Profiles[0].Axes.Axes[0].Curve.Points.Count <= ProfileValidator.MaximumCurvePoints);
        Assert.True(Enum.IsDefined(result.Document.Profiles[0].Axes.Axes[0].Kind));
        Assert.True(Enum.IsDefined(result.Document.Profiles[0].Axes.Axes[0].Curve.Interpolation));
        _ = ProfileSerializer.ToProfile(result.Document.Profiles[0].Axes);
    }

    [Fact]
    public void InvalidAxisSpanAndOverlappingDeadzones_AreResetBeforeRuntimeConstruction()
    {
        var document = ProfileSerializer.CreateDefaultDocument();
        var axis = document.Profiles[0].Axes.Axes[0];
        axis.InputMin = 0.8f;
        axis.InputMax = 0.8005f;
        axis.InnerDeadzone = 0.8f;
        axis.OuterDeadzone = 0.3f;

        var result = ProfileValidator.ValidateAndNormalize(document);
        var normalized = result.Document.Profiles[0].Axes.Axes[0];

        Assert.True(result.WasModified);
        Assert.True(normalized.InputMax - normalized.InputMin >= AxisTune.Core.Axis.AxisConfig.MinimumSpan);
        Assert.True(normalized.InnerDeadzone + normalized.OuterDeadzone <= 0.999f);
        _ = ProfileSerializer.ToProfile(result.Document.Profiles[0].Axes);
    }

    [Fact]
    public void FutureProfileSchema_IsNotRewritten()
    {
        string path = Path.Combine(Path.GetTempPath(), $"axistune-future-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{\"SchemaVersion\":999,\"Profiles\":[]}");

            var result = ProfileDocumentStore.LoadFrom(path);

            Assert.Equal(DocumentLoadStatus.UnsupportedVersion, result.Status);
            Assert.False(result.CanSave);
            Assert.Contains("999", File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void VersionlessProfileDocument_MigratesToCurrentSchema()
    {
        var document = ProfileSerializer.CreateDefaultDocument();
        document.SchemaVersion = null;

        var result = ProfileValidator.ValidateAndNormalize(document);

        Assert.Equal(ProfileValidator.CurrentSchemaVersion, result.Document.SchemaVersion);
        Assert.False(result.WasModified);
    }

    [Fact]
    public void CorruptProfileFile_IsBackedUpBeforeDefaultsAreReturned()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"axistune-corrupt-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "profiles.json");
        try
        {
            const string corrupt = "{ not valid json";
            File.WriteAllText(path, corrupt);

            var result = ProfileDocumentStore.LoadFrom(path);

            Assert.Equal(DocumentLoadStatus.RecoveredDefault, result.Status);
            Assert.Single(result.Value.Profiles);
            string[] backups = Directory.GetFiles(directory, "profiles.json.corrupt-*.bak");
            Assert.Single(backups);
            Assert.Equal(corrupt, File.ReadAllText(backups[0]));
            Assert.Equal(corrupt, File.ReadAllText(path));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void SettingsValidator_RejectsInvalidLanguageTabAndNonFiniteWindow()
    {
        var settings = new AppSettings
        {
            Language = (AppLanguage)99,
            LastTab = 99,
            WindowWidth = double.NaN,
            WindowHeight = double.PositiveInfinity,
        };

        var result = SettingsValidator.ValidateAndNormalize(settings);

        Assert.True(result.WasModified);
        Assert.Equal(AppLanguage.Korean, result.Settings.Language);
        Assert.InRange(result.Settings.LastTab, 0, 3);
        Assert.Null(result.Settings.WindowWidth);
        Assert.Null(result.Settings.WindowHeight);
    }

    [Fact]
    public void FutureSettingsSchema_IsNotRewritten()
    {
        string path = Path.Combine(Path.GetTempPath(), $"axistune-settings-future-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{\"SchemaVersion\":999,\"LastTab\":3}");

            var result = SettingsStore.LoadFrom(path);

            Assert.Equal(DocumentLoadStatus.UnsupportedVersion, result.Status);
            Assert.False(result.CanSave);
            Assert.Contains("999", File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void CorruptSettingsFile_IsBackedUpBeforeDefaultsAreReturned()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"axistune-settings-corrupt-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "settings.json");
        try
        {
            const string corrupt = "not json";
            File.WriteAllText(path, corrupt);

            var result = SettingsStore.LoadFrom(path);

            Assert.Equal(DocumentLoadStatus.RecoveredDefault, result.Status);
            Assert.True(result.CanSave);
            string[] backups = Directory.GetFiles(directory, "settings.json.corrupt-*.bak");
            Assert.Single(backups);
            Assert.Equal(corrupt, File.ReadAllText(backups[0]));
            Assert.Equal(corrupt, File.ReadAllText(path));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void OversizedProfileDocument_IsNotBackedUpOrAllowedToOverwrite()
    {
        string path = Path.Combine(Path.GetTempPath(), $"axistune-oversized-{Guid.NewGuid():N}.json");
        try
        {
            using (var stream = File.Create(path))
                stream.SetLength(4 * 1024 * 1024 + 1);

            var result = ProfileDocumentStore.LoadFrom(path);

            Assert.Equal(DocumentLoadStatus.RecoveredDefault, result.Status);
            Assert.False(result.CanSave);
            Assert.Equal(4 * 1024 * 1024 + 1, new FileInfo(path).Length);
        }
        finally { File.Delete(path); }
    }
}
