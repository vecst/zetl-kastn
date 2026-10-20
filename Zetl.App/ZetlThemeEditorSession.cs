using System.Text.Json;

namespace ZETL;

// Owns the editable theme and the last committed preview baseline. The window
// supplies control values and file-picker results; this session owns persistence.
internal sealed class ZetlThemeEditorSession
{
    private readonly ZetlThemeManager manager;
    private readonly ZetlThemeStore themes;
    private readonly ZetlAppSettingsStore settings;
    private ZetlThemeDocument baseline;
    private string baselineVariant;
    private bool dirty;

    public ZetlThemeEditorSession(
        ZetlThemeManager manager, ZetlThemeStore themes, ZetlAppSettingsStore settings)
    {
        this.manager = manager;
        this.themes = themes;
        this.settings = settings;
        baseline = ZetlThemeDefaults.Clone(manager.CurrentTheme);
        baselineVariant = manager.CurrentVariant;
        WorkingTheme = ZetlThemeDefaults.Clone(baseline);
        Variant = baselineVariant;
    }

    public ZetlThemeDocument WorkingTheme { get; private set; }
    public string Variant { get; private set; }
    public string CurrentVariant => manager.CurrentVariant;
    public ZetlThemePalette ActivePalette =>
        (Variant == "System" ? manager.EffectiveVariant : Variant) == "Light"
            ? WorkingTheme.Light : WorkingTheme.Dark;

    public IReadOnlyList<ZetlThemeDocument> LoadThemes() => themes.LoadAll();

    public void Select(ZetlThemeDocument theme)
    {
        WorkingTheme = ZetlThemeDefaults.Clone(theme);
        MarkDirty();
    }

    public void ChangeVariant(string variant)
    {
        Variant = variant;
        MarkDirty();
    }

    public void MarkDirty() => dirty = true;

    public void Preview() => manager.Apply(WorkingTheme, Variant);

    public bool RequiresSaveAs => ZetlThemeDefaults.IsBuiltIn(WorkingTheme.Id)
        && JsonSerializer.Serialize(WorkingTheme, JsonFile.Options)
            != JsonSerializer.Serialize(ZetlThemeDefaults.FindBuiltIn(WorkingTheme.Id), JsonFile.Options);

    public void Save()
    {
        if (!ZetlThemeDefaults.IsBuiltIn(WorkingTheme.Id)) themes.Save(WorkingTheme);
        manager.Apply(WorkingTheme, Variant);
        settings.Settings.ThemeId = manager.CurrentTheme.Id;
        settings.Settings.ThemeVariant = manager.CurrentVariant;
        settings.Save();
        AcceptBaseline();
    }

    public void SaveAs(string name)
    {
        WorkingTheme.Name = name;
        WorkingTheme.Id = ZetlThemeDefaults.CreateId(name);
        Save();
    }

    // Reloading the catalog selects a fresh working copy and previews it. A
    // successful Save As accepts that copy as the same committed baseline.
    public void AcceptBaseline()
    {
        baseline = ZetlThemeDefaults.Clone(WorkingTheme);
        baselineVariant = Variant;
        dirty = false;
    }

    public void RestoreBaseline()
    {
        if (dirty) manager.Apply(baseline, baselineVariant);
    }

    public void Reset()
    {
        var reset = ZetlThemeDefaults.FindBuiltIn(WorkingTheme.Id) ?? ZetlThemeDefaults.Create();
        if (!ZetlThemeDefaults.IsBuiltIn(WorkingTheme.Id))
        {
            reset.Id = WorkingTheme.Id;
            reset.Name = WorkingTheme.Name;
        }
        WorkingTheme = reset;
        MarkDirty();
    }

    public ZetlThemeDocument Import(string path) => themes.Import(path);
    public void Export(string path) => ZetlThemeStore.Export(path, WorkingTheme);
}
