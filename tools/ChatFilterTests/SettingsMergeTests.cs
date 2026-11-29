using System.Text.Json;
using RynthCore.Engine.UI.Data;

namespace ChatFilterTests;

// A client that hadn't picked up another client's change to the shared rynthchat_settings.json
// (its chat window closed, so it never polled) wrote its stale rules back over it on its next
// save. A save now merges with the file per setting (ChatSettingsMerge): what this client changed
// since its base is its own, the rest is the file's.
internal static partial class Program
{
    private static void SettingsMergeOnSave()
    {
        Case("settings merge: a save never undoes another client's rules");
        const string baseJson = "{\"version\":2,\"fontSize\":10,\"activeChannel\":\"All\",\"filters\":[{\"pattern\":\"old\"}],\"presets\":[{\"id\":\"a\",\"enabled\":true}]}";
        // Another client added a rule and turned a standard filter off.
        const string theirs = "{\"version\":2,\"fontSize\":10,\"activeChannel\":\"Loot\",\"filters\":[{\"pattern\":\"old\"},{\"pattern\":\"new\"}],\"presets\":[]}";
        // This client, stale, changed only its font size and tab.
        const string mine = "{\"version\":2,\"fontSize\":12,\"activeChannel\":\"Combat\",\"filters\":[{\"pattern\":\"old\"}],\"presets\":[{\"id\":\"a\",\"enabled\":true}]}";
        using (var doc = JsonDocument.Parse(ChatSettingsMerge.Merge(baseJson, mine, theirs)))
        {
            JsonElement root = doc.RootElement;
            Check(root.GetProperty("filters").GetArrayLength() == 2, "the other client's new rule stays");
            Check(root.GetProperty("presets").GetArrayLength() == 0, "the other client's standard filter change stays");
            Check(root.GetProperty("fontSize").GetInt32() == 12, "this client's own change is saved");
            Check(root.GetProperty("activeChannel").GetString() == "Combat", "this client's tab is its own");
        }

        // Both changed: this client's rules win (one setting), the other client's font size stays.
        const string theirsFont = "{\"version\":2,\"fontSize\":14,\"activeChannel\":\"All\",\"filters\":[{\"pattern\":\"old\"}],\"presets\":[{\"id\":\"a\",\"enabled\":true}]}";
        const string mineRules = "{\"version\":2,\"fontSize\":10,\"activeChannel\":\"All\",\"filters\":[{\"pattern\":\"mine\"}],\"presets\":[{\"id\":\"a\",\"enabled\":true}]}";
        using (var doc = JsonDocument.Parse(ChatSettingsMerge.Merge(baseJson, mineRules, theirsFont)))
        {
            Check(doc.RootElement.GetProperty("filters")[0].GetProperty("pattern").GetString() == "mine", "this client's rule edit is saved");
            Check(doc.RootElement.GetProperty("fontSize").GetInt32() == 14, "the other client's font size stays");
        }

        // A setting only the file has (a newer build wrote it), and one this client removed.
        const string theirsExtra = "{\"version\":2,\"fontSize\":10,\"activeChannel\":\"All\",\"filters\":[{\"pattern\":\"old\"}],\"presets\":[{\"id\":\"a\",\"enabled\":true}],\"lineColors\":{\"say\":\"#FFFFFF\"}}";
        const string mineNoPresets = "{\"version\":2,\"fontSize\":10,\"activeChannel\":\"All\",\"filters\":[{\"pattern\":\"old\"}]}";
        using (var doc = JsonDocument.Parse(ChatSettingsMerge.Merge(baseJson, mineNoPresets, theirsExtra)))
        {
            Check(doc.RootElement.TryGetProperty("lineColors", out _), "a setting only the file has is kept");
            Check(!doc.RootElement.TryGetProperty("presets", out _), "a setting this client removed stays removed");
        }

        Check(ChatSettingsMerge.Merge(baseJson, mine, baseJson) == mine, "nobody else saved: this client's text as it is");
        Check(ChatSettingsMerge.Merge(null, mine, theirs) == mine, "no base (never loaded): this client's text");
        Check(ChatSettingsMerge.Merge(baseJson, mine, null) == mine, "no file: this client's text");
        Check(ChatSettingsMerge.Merge(baseJson, mine, "{ cut-off") == mine, "a broken file is never merged in");
        Check(ChatSettingsMerge.Merge(baseJson, mine, "[1,2]") == mine, "a file that isn't an object is never merged in");

        // A real settings file through the real serializer: the merge loads back as settings.
        var dtoBase = new RynthChatSettingsDto { Version = 2, FontSize = 10, Filters = new[] { new RynthChatFilterDto { Pattern = "old" } } };
        var dtoTheirs = new RynthChatSettingsDto { Version = 2, FontSize = 10, Filters = new[] { new RynthChatFilterDto { Pattern = "old" }, new RynthChatFilterDto { Pattern = "new" } } };
        var dtoMine = new RynthChatSettingsDto { Version = 2, FontSize = 16, Filters = new[] { new RynthChatFilterDto { Pattern = "old" } } };
        string Ser(RynthChatSettingsDto d) => JsonSerializer.Serialize(d, RynthChatJsonContext.Default.RynthChatSettingsDto);
        RynthChatSettingsDto? back = JsonSerializer.Deserialize(ChatSettingsMerge.Merge(Ser(dtoBase), Ser(dtoMine), Ser(dtoTheirs)),
                                                               RynthChatJsonContext.Default.RynthChatSettingsDto);
        Check(back != null && back.Filters?.Length == 2 && back.FontSize == 16, "serialized settings: merged, and they load back");
    }
}
