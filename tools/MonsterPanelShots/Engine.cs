// The built engine, reached by reflection: its fonts, theme, panel spec, data sources and face.

using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using ImGuiNET;

namespace MonsterPanelShots;

internal sealed unsafe class Engine
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private readonly Assembly _engine;

    public Engine(string bin)
    {
        _engine = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(bin, "RynthCore.Engine.dll"));
        // Nothing of the player's is read: the saved column widths, panel text sizes and theme count
        // as read already, so every picture shows the defaults.
        foreach (string store in new[] { "UI.PanelColumnStore", "UI.PanelTextScale", "ImGuiBackend.RynthTheme" })
            Set(T(store), "_loaded", true);
    }

    public Type T(string name) => _engine.GetType("RynthCore.Engine." + name, true)!;

    private static FieldInfo Field(Type type, string name) =>
        type.GetField(name, All) ?? throw new MissingFieldException(type.Name, name);

    public static void Set(object target, string field, object? value)
    {
        Type type = target as Type ?? target.GetType();
        Field(type, field).SetValue(target is Type ? null : target, value);
    }

    public static object? Get(object target, string field)
    {
        Type type = target as Type ?? target.GetType();
        return Field(type, field).GetValue(target is Type ? null : target);
    }

    public static object? Call(object target, string method, params object?[] args)
    {
        Type type = target as Type ?? target.GetType();
        for (Type? t = type; t != null; t = t.BaseType)
        {
            MethodInfo? m = t.GetMethod(method, All | BindingFlags.DeclaredOnly);
            if (m != null) return m.Invoke(target is Type ? null : target, args);
        }
        throw new MissingMethodException(type.Name, method);
    }

    public object New(string type, params object?[] args) =>
        Activator.CreateInstance(T(type), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, args, null)!;

    /// <summary>The engine's fonts and icons into <paramref name="atlas"/>, at 96 DPI and normal text size;
    /// returns the default font.</summary>
    public ImFontPtr BuildFonts(ImFontAtlasPtr atlas)
    {
        Type fonts = T("ImGuiBackend.ImGuiFonts");
        Call(fonts, "PrepareNativeData");
        var set = (ImFontPtr[])Get(fonts, "Fonts")!;
        Call(fonts, "AddAll", atlas, 1f, new List<int>(), set, Get(fonts, "ScaledFonts"));
        ImFontPtr normal = set[(int)Enum.Parse(T("ImGuiBackend.UiFont"), "Ui11")];
        if (normal.NativePtr == null) throw new InvalidOperationException("no Segoe UI");
        return normal;
    }

    public ImFontPtr Font(string name) =>
        ((ImFontPtr[])Get(T("ImGuiBackend.ImGuiFonts"), "Fonts")!)[(int)Enum.Parse(T("ImGuiBackend.UiFont"), name)];

    public string Icon(string name) => (string)Get(T("ImGuiBackend.PhosphorIcons"), name)!;

    public void ApplyTheme() => Call(T("ImGuiBackend.RynthTheme"), "Apply", ImGui.GetStyle(), 1f);

    public uint Colour(string token)
    {
        PropertyInfo p = T("ImGuiBackend.RynthTheme").GetProperty(token, All)!;
        return (uint)p.GetValue(null)!;
    }

    /// <summary>The Monsters panel's spec, as the engine registers it.</summary>
    public (Vector2 DefaultSize, bool GripInBody) PanelSpec()
    {
        Call(T("ImGuiBackend.Panels.DamageFace"), "Register");
        var entries = (System.Collections.IDictionary)Get(T("ImGuiBackend.ImGuiPanelHost"), "Entries")!;
        object entry = entries["Damage"]!;
        object spec = entry.GetType().GetField("Spec", All)?.GetValue(entry) ?? entry.GetType().GetProperty("Spec", All)!.GetValue(entry)!;
        return ((Vector2)spec.GetType().GetProperty("DefaultSize")!.GetValue(spec)!,
            (bool)spec.GetType().GetProperty("GripInBody")!.GetValue(spec)!);
    }

    private object Source(string name) =>
        T("UI.Data.UiSources").GetField(name, All)?.GetValue(null) ?? T("UI.Data.UiSources").GetProperty(name, All)!.GetValue(null)!;

    public void PublishRules(string json)
    {
        Type payload = T("UI.Panels.MonstersPanel").GetNestedType("Payload", All)!;
        object snapshot = New("UI.Data.MonsterRulesSnapshot", json, JsonSerializer.Deserialize(json, payload));
        Call(Source("MonsterRules"), "Publish", snapshot);
    }

    /// <summary><paramref name="tierJson"/>: RynthAi's answer about difficulty tiers; null = the
    /// server reports none.</summary>
    public void PublishDamage(string rowsJson, string itemsJson, (string, string)[] pets, string? tierJson = null)
    {
        object source = Source("Damage");
        Type type = source.GetType();
        Set(source, "_tier", Call(T("UI.Data.DifficultyTierView"), "Parse", tierJson));
        // An engine built before the rows had a reader of their own has it on the source.
        Type? reader = _engine.GetType("RynthCore.Engine.UI.Data.DamageRows");
        Set(source, "_rows", reader != null ? Call(reader, "Parse", rowsJson) : Call(type, "ParseRows", rowsJson));
        Set(source, "_items", Call(T("UI.Data.CombatItems"), "Parse", itemsJson));
        Set(source, "_pets", pets.ToList());
        Call(source, "Publish", Call(source, "BuildView"));
    }

    /// <summary>RynthAi's settings, when the engine built has the type.</summary>
    public void PublishSettings(string json)
    {
        Type? settings = _engine.GetType("RynthCore.Engine.UI.Data.RynthAiSettings");
        if (settings == null) return;
        Call(Source("Settings"), "Publish", JsonSerializer.Deserialize(json, settings));
    }

    public void PublishDetail(uint wcid, string json)
    {
        object source = Source("MonsterDetail");
        Call(source, "Publish", Call(source.GetType(), "Parse", json, wcid));
    }

    /// <summary>RynthAi's decision, when the engine built has a source for it.</summary>
    public void PublishDecision(uint wcid, string name, string json)
    {
        Type? decision = _engine.GetType("RynthCore.Engine.UI.Data.MonsterDecision");
        if (decision == null) return;
        Call(Source("MonsterDecision"), "Publish", Call(decision, "Read", json, wcid, name));
    }

    public object NewFace() => Activator.CreateInstance(T("ImGuiBackend.Panels.DamageFace"), true)!;

    /// <summary>A Monster Detail face showing a monster, as a click on its name leaves it, without
    /// asking the panel host to open anything.</summary>
    public object NewDetailFace(uint wcid, string name)
    {
        Type type = T("ImGuiBackend.Panels.DamageDetailFace");
        Set(type, "_selectedName", name);
        Set(T("UI.Data.MonsterDetailSource"), "SelectedWcid", wcid);
        return Activator.CreateInstance(type, true)!;
    }

    public object RuleKey(string name, string expression) => Activator.CreateInstance(
        T("UI.Data.MonsterSimpleView").GetNestedType("RuleKey", All)!, name, expression, 0)!;
}
