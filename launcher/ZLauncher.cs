// ZLauncher.cs - StarX's settings panel: one window for the switches `ZX.exe play` takes.
//
// It writes %LOCALAPPDATA%\victory\victory-settings.txt - the very file the F1 menu saves -
// and keeps only its own state (window geometry, game folder, last preset) in panel.ini.
// The layer applies that file over its play defaults at every start. Like the F1 menu, the
// panel keeps what it loaded as its baseline and writes only the rows the user changed: a
// look with no edits writes nothing, so the engine's own defaults keep applying. Every line
// the panel does not offer is put straight back: panel and menu share one source of truth,
// and neither wipes the other's keys.
//
// Built by scripts\build-launcher.ps1 with the C# compiler of the .NET Framework:
//   powershell -ExecutionPolicy Bypass -File scripts\build-launcher.ps1
//
// Command line (checks; neither starts the game):
//   ZLauncher.exe --print [file]   what a save would put in the settings file, and the commands
//   ZLauncher.exe --write          the same save the window does now (nothing, if no row changed)
//
// What the window offers - the tabs, their sections, every row's label and note, the
// choices and the presets - is not in this file: launcher\layout.json decides it. A copy
// beside the exe wins (edit it without rebuilding); otherwise the one compiled into the
// exe is read. A row that is not in the file is not shown and is not written.
//
// One file, five sections: the rows, the two files, the theme, the window, the program.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace StarX.Launcher
{
    // --------------------------------------------------------------------------------------
    // The rows: one per setting the panel offers.
    // --------------------------------------------------------------------------------------
    sealed class Choice
    {
        public readonly string Value;   // the token the row stores (for prompts and the dump: a kind)
        public readonly string Text;    // what the window shows
        // Every settings line this choice writes, for a linked row; empty: only the row's
        // own Key is written (which is every ordinary row).
        public readonly Dictionary<string, string> Sets;

        public Choice(string value, string text) : this(value, text, null) { }

        public Choice(string value, string text, Dictionary<string, string> sets)
        {
            Value = value;
            Text = text;
            Sets = sets ?? new Dictionary<string, string>();
        }

        public override string ToString()
        {
            return Text;
        }
    }

    sealed class Row
    {
        public string Key;              // the settings-file name
        public string Label;            // plain language
        public string Note;             // the one line under it
        public Choice[] Choices;
        public string Default;          // used when the file has no usable value
        public string EmptyIs;          // what an empty value means (the menu's own UNSET_ON and such)
        public string Kind;             // null, "streams" (one atlas replaced) or "dump" (a folder)
        public string[] SetKeys = new string[0]; // every key a choice can write; empty: an ordinary row

        public bool IsLinked { get { return SetKeys.Length > 0; } }
    }

    sealed class Section
    {
        public string Title;
        public string Hint;
        public Row[] Rows;
    }

    sealed class Tab
    {
        public string Title;
        public Section[] Sections;
    }

    sealed class Preset
    {
        public string Title;
        public Dictionary<string, string> Values;
    }

    // --------------------------------------------------------------------------------------
    // The layout: launcher\layout.json, read from beside the exe or from the exe itself.
    // --------------------------------------------------------------------------------------
    static class Layout
    {
        public const string FileName = "layout.json";
        public const string ResourceName = "launcher.layout.json";

        /// <summary>
        /// Reads the tabs and presets. A layout.json beside the exe wins over the built-in
        /// one; every failure comes back as an error and empty lists, so the window still
        /// opens (with nothing to offer) instead of dying at startup.
        /// </summary>
        public static void Load(out Tab[] tabs, out Preset[] presets, out string source, out string error)
        {
            tabs = new Tab[0];
            presets = new Preset[0];
            source = null;
            error = null;

            string text = null;
            string file = null;
            try { file = Path.Combine(Application.StartupPath, FileName); }
            catch (Exception) { file = null; }
            if (file != null)
            {
                try
                {
                    if (File.Exists(file))
                    {
                        text = File.ReadAllText(file);
                        source = file;
                    }
                }
                catch (Exception read)
                {
                    error = "Could not read " + file + ": " + read.Message;
                }
            }
            if (text == null && error == null)
            {
                try
                {
                    using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName))
                    {
                        if (stream != null)
                        {
                            using (StreamReader reader = new StreamReader(stream))
                            {
                                text = reader.ReadToEnd();
                            }
                            source = "built in";
                        }
                    }
                }
                catch (Exception read)
                {
                    error = "Could not read the built-in layout: " + read.Message;
                }
                if (text == null && error == null)
                {
                    error = "No " + FileName + " beside the panel and no built-in layout: nothing to show.";
                }
            }
            if (text == null) return;

            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = 8 * 1024 * 1024;
                Dictionary<string, object> root =
                    serializer.DeserializeObject(text) as Dictionary<string, object>;
                if (root == null) throw new FormatException("the file is empty");
                Notes notes = new Notes();
                tabs = ReadTabs(Arr(root, "tabs"), notes);
                presets = ReadPresets(Arr(root, "presets"));
                // A file with no tabs (or one too malformed to yield any) still opens the
                // window: the buttons, preview and status work, the tab area is empty.
                if (tabs.Length == 0) notes.Lines.Add("layout.json: no tabs");
                error = Merge(error, notes.Lines);
            }
            catch (Exception bad)
            {
                tabs = new Tab[0];
                presets = new Preset[0];
                error = "The layout in " + (source ?? "the panel") + " is not usable (" + bad.Message +
                        "): no settings are shown.";
                error = Merge(error, new string[] { "layout.json: no tabs" });
            }
        }

        /// <summary>What a layout read had to drop, and the keys it kept, so a later row with
        /// the same key can be dropped instead of two combos writing one line.</summary>
        sealed class Notes
        {
            public readonly List<string> Lines = new List<string>();
            public readonly HashSet<string> Keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>The fatal error (if any) and every warning, one per line. The status line
        /// shows the first few; nothing is dropped silently.</summary>
        static string Merge(string error, IList<string> lines)
        {
            if (lines == null || lines.Count == 0) return error;
            StringBuilder sb = new StringBuilder();
            if (!string.IsNullOrEmpty(error)) sb.Append(error.TrimEnd()).Append("\r\n");
            foreach (string line in lines) sb.Append(line).Append("\r\n");
            return sb.ToString().TrimEnd('\r', '\n');
        }

        static Tab[] ReadTabs(object[] raw, Notes notes)
        {
            List<Tab> tabs = new List<Tab>();
            if (raw == null) return tabs.ToArray();
            foreach (object item in raw)
            {
                Dictionary<string, object> node = item as Dictionary<string, object>;
                if (node == null) continue;
                Tab tab = new Tab();
                tab.Title = Str(node, "title");
                if (string.IsNullOrEmpty(tab.Title)) continue;
                List<Section> sections = new List<Section>();
                object[] rawSections = Arr(node, "sections");
                if (rawSections != null)
                {
                    foreach (object section in rawSections)
                    {
                        Section made = ReadSection(section as Dictionary<string, object>, notes);
                        if (made != null) sections.Add(made);
                    }
                }
                tab.Sections = sections.ToArray();
                tabs.Add(tab);
            }
            return tabs.ToArray();
        }

        static Section ReadSection(Dictionary<string, object> node, Notes notes)
        {
            if (node == null) return null;
            Section section = new Section();
            section.Title = Str(node, "title");
            if (string.IsNullOrEmpty(section.Title)) return null;
            section.Hint = Str(node, "hint");
            List<Row> rows = new List<Row>();
            object[] rawRows = Arr(node, "rows");
            if (rawRows != null)
            {
                foreach (object item in rawRows)
                {
                    Row made = ReadRow(item as Dictionary<string, object>, notes);
                    if (made != null) rows.Add(made);
                }
            }
            section.Rows = rows.ToArray();
            return section;
        }

        static Row ReadRow(Dictionary<string, object> node, Notes notes)
        {
            if (node == null)
            {
                notes.Lines.Add("layout.json: a row is not an object \u2014 row hidden");
                return null;
            }
            Row row = new Row();
            row.Key = Str(node, "key");
            row.Label = Str(node, "label");
            if (string.IsNullOrEmpty(row.Key))
            {
                notes.Lines.Add("layout.json: a row has no key \u2014 row hidden");
                return null;
            }
            if (!SettingsDocument.IsVictoryKey(row.Key))
            {
                notes.Lines.Add("layout.json: row " + row.Key + " has a key that is not VICTORY_ \u2014 row hidden");
                return null;
            }
            if (string.IsNullOrEmpty(row.Label))
            {
                notes.Lines.Add("layout.json: row " + row.Key + " has no label \u2014 row hidden");
                return null;
            }
            if (notes.Keys.Contains(row.Key))
            {
                notes.Lines.Add("layout.json: duplicate row " + row.Key + " \u2014 later one hidden");
                return null;
            }
            row.Note = Str(node, "note");
            row.Default = Str(node, "default") ?? "";
            row.EmptyIs = Str(node, "emptyIs");
            string kind = Str(node, "kind");
            row.Kind = (kind == "streams" || kind == "dump") ? kind : null;

            List<Choice> choices = new List<Choice>();
            object[] rawChoices = Arr(node, "choices");
            if (rawChoices != null)
            {
                foreach (object item in rawChoices)
                {
                    Dictionary<string, object> choiceNode = item as Dictionary<string, object>;
                    if (choiceNode == null) continue;
                    object rawValue;
                    if (!choiceNode.TryGetValue("value", out rawValue)) continue;
                    string value = Words(rawValue) ?? "";
                    string text = Str(choiceNode, "text");
                    if (text == null) text = value;
                    Dictionary<string, string> sets = null;
                    Dictionary<string, object> rawSets = Obj(choiceNode, "set");
                    if (rawSets != null)
                    {
                        sets = new Dictionary<string, string>();
                        foreach (KeyValuePair<string, object> pair in rawSets)
                        {
                            string written = Words(pair.Value);
                            if (written != null && SettingsDocument.IsVictoryKey(pair.Key)) sets[pair.Key] = written;
                        }
                    }
                    choices.Add(new Choice(value, text, sets));
                }
            }
            if (choices.Count == 0)
            {
                notes.Lines.Add("layout.json: row " + row.Key + " has no choices \u2014 row hidden");
                return null;
            }
            row.Choices = choices.ToArray();

            // The union of what any choice writes, in first-seen order: the keys a save has
            // to weigh against the baseline for this row.
            List<string> keys = new List<string>();
            foreach (Choice choice in row.Choices)
            {
                foreach (string key in choice.Sets.Keys)
                {
                    if (!keys.Contains(key)) keys.Add(key);
                }
            }
            row.SetKeys = keys.ToArray();

            // A linked row is all or nothing: if one choice writes only some of the row's
            // keys, picking it would leave the rest at whatever the file held, which is not
            // what its label promises. Such a row is hidden, not half-applied.
            if (row.IsLinked)
            {
                foreach (Choice choice in row.Choices)
                {
                    foreach (string key in row.SetKeys)
                    {
                        if (choice.Sets.ContainsKey(key)) continue;
                        notes.Lines.Add("layout.json: row " + row.Key +
                                        " has a choice that does not set " + key + " \u2014 row hidden");
                        return null;
                    }
                }
            }
            notes.Keys.Add(row.Key);
            return row;
        }

        static Preset[] ReadPresets(object[] raw)
        {
            List<Preset> presets = new List<Preset>();
            if (raw == null) return presets.ToArray();
            foreach (object item in raw)
            {
                Dictionary<string, object> node = item as Dictionary<string, object>;
                if (node == null) continue;
                Preset preset = new Preset();
                preset.Title = Str(node, "title");
                if (string.IsNullOrEmpty(preset.Title)) continue;
                preset.Values = new Dictionary<string, string>();
                Dictionary<string, object> values = Obj(node, "values");
                if (values != null)
                {
                    foreach (KeyValuePair<string, object> pair in values)
                    {
                        string value = Words(pair.Value);
                        if (value != null && SettingsDocument.IsVictoryKey(pair.Key)) preset.Values[pair.Key] = value;
                    }
                }
                presets.Add(preset);
            }
            return presets.ToArray();
        }

        static Dictionary<string, object> Obj(Dictionary<string, object> node, string name)
        {
            object value;
            if (node == null || !node.TryGetValue(name, out value)) return null;
            return value as Dictionary<string, object>;
        }

        static object[] Arr(Dictionary<string, object> node, string name)
        {
            object value;
            if (node == null || !node.TryGetValue(name, out value)) return null;
            return value as object[];
        }

        static string Str(Dictionary<string, object> node, string name)
        {
            object value;
            if (node == null || !node.TryGetValue(name, out value)) return null;
            return Words(value);
        }

        /// <summary>A JSON scalar as the settings-file text: a string as it is, anything else
        /// written the plain way (so "0" and 0 both mean 0).</summary>
        static string Words(object value)
        {
            if (value == null) return null;
            string text = value as string;
            if (text != null) return text;
            if (value is bool) return ((bool)value) ? "1" : "0";
            return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    static class Config
    {
        public const string ExeName = "ZX.exe";
        public const string PendingName = "ZX-pending.exe";
        public const string SpotCmd = "ZZZ - play.cmd";
        public const string DumpDir = "shaders-dump";

        // The one settings key named here: the waits row, whose off state has to drag the
        // held-frame limit with it (see Compose). Every other key comes from the layout.
        public const string KWait = "VICTORY_PIPELINE_WAIT_ALL";
        public const string KHeld = "VICTORY_HELD_FRAME_MS";

        // panel.ini's own keys: 1 when the HELD_FRAME_MS line in the settings file is the
        // panel's ("20000" written because the waits were turned off), not the user's, and the
        // SHA-256 of the file text that write produced. Only a flag whose hash still matches
        // the file on disk lets a later save remove the line again: any external write (the
        // F1 menu, a hand edit) changes the hash and the panel silently drops its claim.
        public const string IniHeldOwned = "held_owned";
        public const string IniHeldHash = "held_hash";

        public const string DefaultGameDir = @"D:\Installed_Games\GTA6\GTA6.Xbox.v1.0.2.1-CYBERLEEK";

        // -- what the layout decided ---------------------------------------------------------
        // Filled by the static constructor before anything reads a row: the tabs, every row
        // in tab order, and the presets in file order.
        public static readonly Tab[] Tabs;
        public static readonly Row[] Rows;
        public static readonly Preset[] Presets;
        public static readonly string LayoutSource;
        public static readonly string LayoutError;

        static Config()
        {
            Tab[] tabs;
            Preset[] presets;
            string source;
            string error;
            Layout.Load(out tabs, out presets, out source, out error);
            Tabs = tabs;
            Presets = presets;
            LayoutSource = source;
            LayoutError = error;
            Rows = AllRows(tabs);
        }

        static Row[] AllRows(Tab[] tabs)
        {
            List<Row> rows = new List<Row>();
            foreach (Tab tab in tabs)
            {
                foreach (Section section in tab.Sections)
                {
                    rows.AddRange(section.Rows);
                }
            }
            return rows.ToArray();
        }

        public static Row FindRow(string key)
        {
            foreach (Row row in Rows)
            {
                if (row.Key == key) return row;
            }
            return null;
        }

        public static Preset FindPreset(string title)
        {
            foreach (Preset preset in Presets)
            {
                if (preset.Title == title) return preset;
            }
            return null;
        }

        /// <summary>The row of a kind ("streams", "dump"), or null when the layout has none.</summary>
        public static Row RowOfKind(string kind)
        {
            foreach (Row row in Rows)
            {
                if (row.Kind == kind) return row;
            }
            return null;
        }

        // -- where the files are ------------------------------------------------------------
        public static readonly string VictoryHome = ResolveVictoryHome();
        public static readonly string SettingsPath = Path.Combine(VictoryHome, "victory-settings.txt");
        public static readonly string IniPath = Path.Combine(VictoryHome, "panel.ini");

        /// <summary>The settings folder as the footer names it: %LOCALAPPDATA%\victory when
        /// that is where they go, the folder itself (no file name) when VICTORY_HOME moved
        /// them somewhere else.</summary>
        public static readonly string SettingsFolderLabel = ResolveSettingsFolderLabel();

        static string ResolveVictoryHome()
        {
            // The layer itself honours VICTORY_HOME (play.rs, home()); the panel follows it, so a
            // test folder can hold both sides' files without touching the real ones.
            string named = Environment.GetEnvironmentVariable("VICTORY_HOME");
            if (!string.IsNullOrEmpty(named)) return named;
            return DefaultVictoryHome();
        }

        static string ResolveSettingsFolderLabel()
        {
            string named = Environment.GetEnvironmentVariable("VICTORY_HOME");
            if (!string.IsNullOrEmpty(named) && !SameFolder(named, DefaultVictoryHome()))
            {
                return named;
            }
            return @"%LOCALAPPDATA%\victory";
        }

        static string DefaultVictoryHome()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, "victory");
        }

        static bool SameFolder(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            try
            {
                char[] trim = { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar };
                a = Path.GetFullPath(a).TrimEnd(trim);
                b = Path.GetFullPath(b).TrimEnd(trim);
            }
            catch (Exception)
            {
                return false;
            }
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        // -- reading the settings file ------------------------------------------------------
        static string TokenFor(Row row, string raw)
        {
            return TokenFor(row.Kind, row.EmptyIs, raw);
        }

        /// <summary>The panel's token for a raw settings value. The row's kind, not its key
        /// name, says whether the value is an atlas or a dump folder.</summary>
        static string TokenFor(string kind, string emptyIs, string raw)
        {
            if (kind == "streams")
            {
                if (raw.Length == 0) return "gamepad";
                if (raw.EndsWith("input_icons_kbm.kbdonly.gfx", StringComparison.OrdinalIgnoreCase)) return "keyboard";
                if (raw.EndsWith("input_icons_kbm.gfx", StringComparison.OrdinalIgnoreCase)) return "both";
                return raw; // someone else's replacement: keep it until the user picks one of ours
            }
            if (kind == "dump")
            {
                if (raw.Length == 0) return "off";
                if (raw.TrimEnd('\\', '/').EndsWith(DumpDir, StringComparison.OrdinalIgnoreCase)) return "on";
                return raw;
            }
            if (raw.Length == 0 && emptyIs != null) return emptyIs;
            return raw;
        }

        /// <summary>The value actually written for a token; null: the line is left out.</summary>
        public static string WrittenValue(Row row, string token, string gameDir)
        {
            return WrittenValue(row.Kind, token, gameDir);
        }

        static string WrittenValue(string kind, string token, string gameDir)
        {
            if (kind == "streams")
            {
                string atlas = StreamsAtlasFor(token);
                if (atlas != null) return "data.rpf@293433344=" + Path.Combine(VictoryHome, atlas);
                if (token == "gamepad") return null;
                return token;
            }
            if (kind == "dump")
            {
                if (token == "off") return null;
                if (token == "on") return string.IsNullOrEmpty(gameDir) ? DumpDir : Path.Combine(gameDir, DumpDir);
                return token;
            }
            if (token.Length == 0) return null;
            return token;
        }

        /// <summary>The atlas file a prompts token names, or null when it names none of ours.</summary>
        public static string StreamsAtlasFor(string token)
        {
            if (token == "both") return "input_icons_kbm.gfx";
            if (token == "keyboard") return "input_icons_kbm.kbdonly.gfx";
            return null;
        }

        public static Dictionary<string, string> LoadValues(out string warning)
        {
            warning = null;
            SettingsDocument doc;
            try
            {
                doc = SettingsDocument.Read(SettingsPath);
            }
            catch (Exception error)
            {
                warning = "Could not read " + SettingsPath + " (" + error.Message + "); showing the defaults.";
                doc = new SettingsDocument();
            }
            Dictionary<string, string> values = new Dictionary<string, string>();
            foreach (Row row in Rows)
            {
                string raw = doc.Get(row.Key);
                values[row.Key] = (raw == null) ? row.Default : TokenFor(row, raw);
            }
            // A linked row's choice is the one whose set matches what the file holds for the
            // keys it writes; when none does, the row holds the marked "keep" token so the
            // combo words it that way and a save leaves the file's own combination alone.
            foreach (Row row in Rows)
            {
                if (!row.IsLinked) continue;
                string matched = LinkedToken(row, FileValues(doc, row.SetKeys));
                values[row.Key] = matched ?? KeepToken(values[row.Key]);
            }
            return values;
        }

        /// <summary>The choice whose set matches every value <paramref name="values"/> holds
        /// for the row's keys, or null when none does.</summary>
        public static string LinkedToken(Row row, Dictionary<string, string> values)
        {
            foreach (Choice choice in row.Choices)
            {
                if (choice.Sets.Count == 0) continue;
                bool all = true;
                foreach (KeyValuePair<string, string> pair in choice.Sets)
                {
                    string current;
                    if (!values.TryGetValue(pair.Key, out current) || current != pair.Value)
                    {
                        all = false;
                        break;
                    }
                }
                if (all) return choice.Value;
            }
            return null;
        }

        /// <summary>What the settings file holds for these keys (absent: empty), the way a
        /// linked row compares them with its choices.</summary>
        static Dictionary<string, string> FileValues(SettingsDocument doc, string[] keys)
        {
            Dictionary<string, string> values = new Dictionary<string, string>();
            foreach (string key in keys)
            {
                string raw = doc.Get(key);
                values[key] = (raw == null) ? "" : TokenFor(null, null, raw);
            }
            return values;
        }

        public static Choice FindChoice(Row row, string token)
        {
            foreach (Choice choice in row.Choices)
            {
                if (choice.Value == token) return choice;
            }
            return null;
        }

        // A linked row whose file holds a combination none of its choices names shows the
        // "keep what F1 saved" item. Its token must not be one of the choice values (the
        // fallback is often the same text, e.g. "720"), so it carries a marker no settings
        // line can hold; a save writes nothing for it and the file keeps its pair.
        public const string KeepPrefix = "\u0001";

        public static string KeepToken(string value)
        {
            return KeepPrefix + (value ?? "");
        }

        public static bool IsKeep(string token)
        {
            return token != null && token.StartsWith(KeepPrefix, StringComparison.Ordinal);
        }

        public static string KeepValue(string token)
        {
            return IsKeep(token) ? token.Substring(KeepPrefix.Length) : token;
        }

        /// <summary>
        /// The file as a save would write it: the rows the user changed since
        /// <paramref name="baseline"/> over the file's other lines, or null when no row changed.
        /// The F1 menu's rule (menu.rs, save): an untouched setting is not a line, so the
        /// engine's own default keeps applying and a look with no edits changes nothing.
        /// </summary>
        public static SettingsDocument Compose(Dictionary<string, string> values,
                                               Dictionary<string, string> baseline, string gameDir,
                                               bool heldOwned, string heldHash,
                                               Dictionary<string, string> extra,
                                               out bool heldOwnedAfter)
        {
            heldOwnedAfter = false;
            SettingsDocument doc = SettingsDocument.Read(SettingsPath);
            // The claim is only good while the file is still the text the panel last wrote: a
            // 20000 that the F1 menu or a hand edit re-asserted changes the hash, so the line
            // is then someone else's and is left alone.
            bool ownsHeld = heldOwned && !string.IsNullOrEmpty(heldHash) &&
                            heldHash == SettingsDocument.Hash(doc.RawText);
            bool changed = false;
            foreach (Row row in Rows)
            {
                string was;
                if (!baseline.TryGetValue(row.Key, out was)) was = null;
                if (values[row.Key] == was) continue; // untouched: the file's line stays as it is
                if (row.IsLinked)
                {
                    // Every line of the chosen set, each only when the file does not already
                    // hold it: picking a combination that changes one key writes one key.
                    // The "keep" token names no choice, so it writes nothing at all.
                    Choice chosen = FindChoice(row, values[row.Key]);
                    if (chosen == null || chosen.Sets.Count == 0) continue;
                    foreach (KeyValuePair<string, string> pair in chosen.Sets)
                    {
                        string written = WrittenValue(pair.Key == row.Key ? row.Kind : null, pair.Value, gameDir);
                        string now = doc.Get(pair.Key);
                        if (written == null ? string.IsNullOrEmpty(now) : written == now) continue;
                        changed = true;
                        if (written == null) doc.Remove(pair.Key);
                        else doc.Set(pair.Key, written);
                    }
                    continue;
                }
                changed = true;
                string value = WrittenValue(row, values[row.Key], gameDir);
                if (value == null) doc.Remove(row.Key);
                else doc.Set(row.Key, value);
            }
            // With the waits off, nothing else bounds a held frame under the title's 30 s
            // watchdog; with them on, the layer's own limit is right and the line goes. Only
            // when the row was changed here, and only a line the panel wrote: the panel tracks
            // that in panel.ini (held_owned + held_hash), so a 20000 the user typed is never
            // removed. A layout without the waits row never reaches this, and writes no held
            // line.
            string waitWas;
            if (!baseline.TryGetValue(KWait, out waitWas)) waitWas = null;
            string waitNow;
            if (values.TryGetValue(KWait, out waitNow) && waitNow != waitWas)
            {
                if (waitNow == "0")
                {
                    // Already 20000 in the file: nothing to write, and no claim either (the
                    // line came with the file, not from this save).
                    if (doc.Get(KHeld) != "20000")
                    {
                        doc.Set(KHeld, "20000");
                        changed = true;
                        ownsHeld = true;
                    }
                }
                else
                {
                    if (ownsHeld && doc.Get(KHeld) == "20000")
                    {
                        doc.Remove(KHeld);
                        changed = true;
                    }
                    ownsHeld = false;
                }
            }
            // A preset's keys are written one by one, whether or not they form a whole linked
            // choice: a preset that names only some of a row's keys still writes those keys.
            if (extra != null)
            {
                foreach (KeyValuePair<string, string> pair in extra)
                {
                    string token = pair.Value ?? "";
                    Row row = FindRow(pair.Key);
                    string written = row != null
                        ? WrittenValue(row, token, gameDir)
                        : (token.Length == 0 ? null : token);
                    string now = doc.Get(pair.Key);
                    if (written == null ? string.IsNullOrEmpty(now) : written == now) continue;
                    changed = true;
                    if (written == null) doc.Remove(pair.Key);
                    else doc.Set(pair.Key, written);
                }
            }
            heldOwnedAfter = ownsHeld && doc.Get(KHeld) == "20000";
            return changed ? doc : null;
        }

        public static bool TryWriteSettings(Dictionary<string, string> values,
                                            Dictionary<string, string> baseline, string gameDir,
                                            out bool wrote, out string error,
                                            Dictionary<string, string> extra = null)
        {
            wrote = false;
            error = null;
            try
            {
                // panel.ini says whether the held-frame line is ours, and the hash says the
                // file is still the text that line came with; the answer can change in this
                // save (the waits row), so it is read here and written back only when a
                // settings line was written at all: a save with no edits touches neither file.
                IniDocument ini = IniDocument.Read(Config.IniPath);
                string previousOwned = ini.Get(Config.IniHeldOwned);
                string previousHash = ini.Get(Config.IniHeldHash);
                bool heldOwnedAfter;
                SettingsDocument doc = Compose(values, baseline, gameDir,
                    previousOwned == "1", previousHash, extra, out heldOwnedAfter);
                if (doc == null) return true;
                string text = doc.ToText();
                if (heldOwnedAfter)
                {
                    ini.Set(Config.IniHeldOwned, "1");
                    ini.Set(Config.IniHeldHash, SettingsDocument.Hash(text));
                }
                else
                {
                    ini.Remove(Config.IniHeldOwned);
                    ini.Remove(Config.IniHeldHash);
                }
                // panel.ini before the settings file, always: a hash that is ahead of the
                // file matches no text on disk and is inert, while a hash left behind a
                // changed file would claim ownership the panel no longer has.
                try
                {
                    ini.Save(Config.IniPath);
                }
                catch (Exception)
                {
                    // Ownership is then simply not claimed; the settings write still goes
                    // ahead, and any stale hash in panel.ini matches nothing.
                }
                try
                {
                    SettingsDocument.WriteFileAtomic(SettingsPath, text);
                }
                catch (Exception)
                {
                    // The settings file did not change, so put the old claim back: a failed
                    // restore is acceptable (a stale hash matches no on-disk text).
                    try
                    {
                        if (previousOwned == null) ini.Remove(Config.IniHeldOwned);
                        else ini.Set(Config.IniHeldOwned, previousOwned);
                        if (previousHash == null) ini.Remove(Config.IniHeldHash);
                        else ini.Set(Config.IniHeldHash, previousHash);
                        ini.Save(Config.IniPath);
                    }
                    catch (Exception)
                    {
                    }
                    throw;
                }
                wrote = true;
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }

        // -- the game folder ----------------------------------------------------------------
        public static string FindGameDir(string saved)
        {
            List<string> candidates = new List<string>();
            if (!string.IsNullOrEmpty(saved)) candidates.Add(saved);
            candidates.Add(DefaultGameDir);
            candidates.Add(Application.StartupPath);
            foreach (string candidate in candidates)
            {
                try
                {
                    if (!string.IsNullOrEmpty(candidate) && File.Exists(Path.Combine(candidate, ExeName)))
                    {
                        return candidate.TrimEnd('\\');
                    }
                }
                catch (Exception)
                {
                    // a nonsense saved path is just skipped
                }
            }
            return null;
        }

        // -- the processes ------------------------------------------------------------------
        /// <summary>The image a process was started from, or null when Windows will not say
        /// (access denied, already gone, a module it cannot read): such a process is not ours.</summary>
        public static string ModulePath(Process process)
        {
            try
            {
                ProcessModule module = process.MainModule;
                if (module == null) return null;
                string path = module.FileName;
                return string.IsNullOrEmpty(path) ? null : path;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>ZX.exe runs of this game folder only: a run of another folder (or anything
        /// else named ZX.exe) is not the panel's to end or to wait for.</summary>
        public static Process[] GameProcessesIn(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir)) return new Process[0];
            string folder;
            try
            {
                folder = Path.GetFullPath(gameDir)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
            }
            catch (Exception)
            {
                return new Process[0];
            }
            Process[] named;
            try
            {
                named = Process.GetProcessesByName("ZX");
            }
            catch (Exception)
            {
                return new Process[0];
            }
            List<Process> ours = new List<Process>();
            foreach (Process process in named)
            {
                string path = ModulePath(process);
                bool here = false;
                if (path != null)
                {
                    try
                    {
                        here = Path.GetFullPath(path).StartsWith(folder, StringComparison.OrdinalIgnoreCase);
                    }
                    catch (Exception)
                    {
                        here = false;
                    }
                }
                if (here) ours.Add(process);
                else process.Dispose();
            }
            return ours.ToArray();
        }

        public static bool WaitForNoGame(int seconds, string gameDir)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < deadline)
            {
                Process[] running = GameProcessesIn(gameDir);
                foreach (Process p in running) p.Dispose();
                if (running.Length == 0) return true;
                System.Threading.Thread.Sleep(250);
            }
            Process[] left = GameProcessesIn(gameDir);
            foreach (Process p in left) p.Dispose();
            return left.Length == 0;
        }

        // -- the window geometry ------------------------------------------------------------
        public static bool TryParseGeometry(string text, out Rectangle bounds)
        {
            bounds = Rectangle.Empty;
            if (string.IsNullOrEmpty(text)) return false;
            Match match = Regex.Match(text, @"^\s*(\d{3,4})x(\d{3,4})([+-]\d{1,4})([+-]\d{1,4})\s*$");
            if (!match.Success) return false;
            int width = int.Parse(match.Groups[1].Value);
            int height = int.Parse(match.Groups[2].Value);
            int x = int.Parse(match.Groups[3].Value);
            int y = int.Parse(match.Groups[4].Value);
            if (width < 600 || width > 4000 || height < 400 || height > 3000) return false;
            bounds = new Rectangle(x, y, width, height);
            return true;
        }

        public static bool VisibleOnScreen(Rectangle bounds)
        {
            foreach (Screen screen in Screen.AllScreens)
            {
                if (screen.WorkingArea.IntersectsWith(bounds)) return true;
            }
            return false;
        }

        // -- what the window shows ----------------------------------------------------------
        public static string ShownFor(Row row, string token)
        {
            foreach (Choice choice in row.Choices)
            {
                if (choice.Value == token) return choice.Text;
            }
            string what = Config.KeepValue(token);
            if (row.Kind == "streams" || row.Kind == "dump")
            {
                try { what = Path.GetFileName(what.TrimEnd('\\', '/')); }
                catch (Exception) { what = token; }
                if (string.IsNullOrEmpty(what)) what = "(empty)";
            }
            if (string.IsNullOrEmpty(what)) what = "(empty)";
            return "keep what F1 saved: " + what;
        }

        public static string PreviewCommands(string gameDir)
        {
            StringBuilder sb = new StringBuilder();
            if (string.IsNullOrEmpty(gameDir) || !File.Exists(Path.Combine(gameDir, ExeName)))
            {
                sb.Append("Play: no ZX.exe in a game folder yet - choose the folder first.\r\n");
                return sb.ToString();
            }
            if (File.Exists(Path.Combine(gameDir, PendingName)))
            {
                sb.Append("ZX-pending.exe is beside ZX.exe: it is swapped in before Play.\r\n\r\n");
            }
            sb.Append("Play (working folder: ").Append(gameDir).Append("):\r\n  \"")
              .Append(Path.Combine(gameDir, ExeName)).Append("\" play\r\n\r\n");
            sb.Append("From the captured spot (mirrors the golden saves, then restarts at the captured save):\r\n")
              .Append("  cd /d \"").Append(gameDir).Append("\"\r\n")
              .Append("  cmd /c \"").Append(SpotCmd).Append("\"\r\n");
            return sb.ToString();
        }

        public static string PreviewText(string gameDir, Dictionary<string, string> values)
        {
            return "Settings file it writes:\r\n  " + SettingsPath + "\r\n\r\n" + PreviewCommands(gameDir);
        }
    }

    // --------------------------------------------------------------------------------------
    // victory-settings.txt: KEY=VALUE lines, the panel's own over the file's others.
    // --------------------------------------------------------------------------------------
    sealed class SettingsDocument
    {
        readonly List<KeyValuePair<string, string>> _lines = new List<KeyValuePair<string, string>>();

        /// <summary>The file's text exactly as it was read: the panel's ownership of a line it
        /// wrote is bound to this, so any external write (the F1 menu, a hand edit) drops it.
        /// Empty when there was no file.</summary>
        public string RawText = "";

        public static SettingsDocument Read(string path)
        {
            SettingsDocument doc = new SettingsDocument();
            string raw;
            try
            {
                raw = File.ReadAllText(path);
            }
            catch (FileNotFoundException)
            {
                return doc;
            }
            catch (DirectoryNotFoundException)
            {
                return doc;
            }
            doc.RawText = raw;
            string[] text = raw.Replace("\r\n", "\n").Split('\n');
            foreach (string line in text)
            {
                int equals = line.IndexOf('=');
                if (equals <= 0) continue;
                string key = line.Substring(0, equals).Trim();
                string value = line.Substring(equals + 1).Trim();
                if (!IsVictoryKey(key)) continue;
                doc.Set(key, value);
            }
            return doc;
        }

        public static bool IsVictoryKey(string key)
        {
            if (!key.StartsWith("VICTORY_", StringComparison.Ordinal)) return false;
            foreach (char c in key)
            {
                bool ok = (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_';
                if (!ok) return false;
            }
            return true;
        }

        /// <summary>The lowercase hex SHA-256 of a piece of settings text: what panel.ini
        /// remembers beside held_owned, so ownership names exactly the file content the panel
        /// last wrote and not just the value 20000.</summary>
        public static string Hash(string text)
        {
            using (System.Security.Cryptography.SHA256 sha =
                   System.Security.Cryptography.SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(new UTF8Encoding(false).GetBytes(text ?? ""));
                StringBuilder sb = new StringBuilder(bytes.Length * 2);
                foreach (byte b in bytes) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        public string Get(string key)
        {
            // The layer takes the last line for a name, so the panel does too.
            for (int i = _lines.Count - 1; i >= 0; i--)
            {
                if (_lines[i].Key == key) return _lines[i].Value;
            }
            return null;
        }

        public void Set(string key, string value)
        {
            for (int i = 0; i < _lines.Count; i++)
            {
                if (_lines[i].Key == key)
                {
                    _lines[i] = new KeyValuePair<string, string>(key, value);
                    return;
                }
            }
            _lines.Add(new KeyValuePair<string, string>(key, value));
        }

        public void Remove(string key)
        {
            for (int i = _lines.Count - 1; i >= 0; i--)
            {
                if (_lines[i].Key == key) _lines.RemoveAt(i);
            }
        }

        public string ToText()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("# Saved by the ZX settings panel; applied over the play settings at every start (an empty value: unset).\r\n");
            foreach (KeyValuePair<string, string> line in _lines)
            {
                sb.Append(line.Key).Append('=').Append(line.Value).Append("\r\n");
            }
            return sb.ToString();
        }

        public string Save(string path)
        {
            string folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            string text = ToText();
            WriteFileAtomic(path, text);
            return text;
        }

        public static void WriteFileAtomic(string path, string text)
        {
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, text, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                try
                {
                    File.Replace(temporary, path, null);
                }
                catch (IOException)
                {
                    File.Copy(temporary, path, true);
                    File.Delete(temporary);
                }
                catch (UnauthorizedAccessException)
                {
                    File.Copy(temporary, path, true);
                    File.Delete(temporary);
                }
            }
            else
            {
                try
                {
                    File.Move(temporary, path);
                }
                catch (IOException)
                {
                    File.Copy(temporary, path, true);
                    File.Delete(temporary);
                }
            }
        }
    }

    // --------------------------------------------------------------------------------------
    // panel.ini: the window's own state only - geometry, game folder, last preset.
    // --------------------------------------------------------------------------------------
    sealed class IniDocument
    {
        readonly Dictionary<string, string> _values =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static IniDocument Read(string path)
        {
            IniDocument ini = new IniDocument();
            string[] text;
            try
            {
                text = File.ReadAllLines(path);
            }
            catch (Exception)
            {
                return ini;
            }
            foreach (string line in text)
            {
                int equals = line.IndexOf('=');
                if (equals <= 0) continue;
                ini._values[line.Substring(0, equals).Trim()] = line.Substring(equals + 1).Trim();
            }
            return ini;
        }

        public string Get(string key)
        {
            string value;
            return _values.TryGetValue(key, out value) ? value : null;
        }

        public void Set(string key, string value)
        {
            _values[key] = value;
        }

        public void Remove(string key)
        {
            _values.Remove(key);
        }

        public void Save(string path)
        {
            string folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            StringBuilder sb = new StringBuilder();
            string[] order = new string[] { "geometry", "game_dir", "last_preset", "held_owned", "held_hash" };
            foreach (string key in order)
            {
                string value = Get(key);
                if (value != null) sb.Append(key).Append('=').Append(value).Append("\r\n");
            }
            SettingsDocument.WriteFileAtomic(path, sb.ToString());
        }
    }

    // --------------------------------------------------------------------------------------
    // The look: black, white and blue. The palette, the rounded shapes and the typefaces;
    // every control below paints its own pixels, so none of Windows' white chrome shows.
    // --------------------------------------------------------------------------------------
    static class Theme
    {
        public static readonly Color BgDeep = C(0x04, 0x07, 0x0B);
        public static readonly Color BgMid = C(0x0A, 0x14, 0x1E);
        public static readonly Color BgLow = C(0x06, 0x0C, 0x12);
        public static readonly Color CardTop = C(0x0C, 0x17, 0x22);
        public static readonly Color CardBottom = C(0x08, 0x0F, 0x17);
        public static readonly Color CardBorder = C(0x16, 0x32, 0x4A);
        public static readonly Color Text = C(0xED, 0xF3, 0xFA);
        public static readonly Color Muted = C(0x8A, 0xA0, 0xB6);
        public static readonly Color Accent = C(0x22, 0xB8, 0xFF);
        public static readonly Color AccentDeep = C(0x0E, 0x6F, 0xA8);
        public static readonly Color AccentLight = C(0x7F, 0xD4, 0xFF);
        public static readonly Color Selection = C(0x10, 0x28, 0x3C);
        public static readonly Color SelectionHover = C(0x14, 0x32, 0x4A);
        public static readonly Color Input = C(0x0A, 0x12, 0x19);
        public static readonly Color InputBorder = C(0x1B, 0x3A, 0x52);
        public static readonly Color Disabled = C(0x44, 0x57, 0x6B);
        public static readonly Color HeaderTop = C(0x05, 0x0A, 0x10);
        public static readonly Color HeaderBottom = C(0x0A, 0x16, 0x22);
        public static readonly Color PreviewText = C(0x9F, 0xD8, 0xFF);
        public static readonly Color Glow = Color.FromArgb(90, 0x0B, 0x3A, 0x57);
        public static readonly Color RowLine = C(0x0F, 0x20, 0x2E);

        static Color C(int r, int g, int b)
        {
            return Color.FromArgb(r, g, b);
        }

        /// <summary>The window's own gradient at a given y, so a control that must fill its
        /// square corners (a Button cannot be transparent) can blend in exactly.</summary>
        public static Color BackgroundAt(int y, int height)
        {
            if (height <= 0) return BgDeep;
            float t = Math.Max(0F, Math.Min(1F, y / (float)height));
            if (t <= 0.55F) return Blend(BgDeep, BgMid, t / 0.55F);
            return Blend(BgMid, BgLow, (t - 0.55F) / 0.45F);
        }

        public static Color Blend(Color a, Color b, float t)
        {
            t = Math.Max(0F, Math.Min(1F, t));
            return Color.FromArgb(
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        public static Color Lighten(Color color, float amount)
        {
            return Color.FromArgb(
                Math.Min(255, (int)Math.Round(color.R + (255 - color.R) * amount)),
                Math.Min(255, (int)Math.Round(color.G + (255 - color.G) * amount)),
                Math.Min(255, (int)Math.Round(color.B + (255 - color.B) * amount)));
        }

        public static Color Darken(Color color, float amount)
        {
            return Color.FromArgb(
                Math.Max(0, (int)Math.Round(color.R * (1F - amount))),
                Math.Max(0, (int)Math.Round(color.G * (1F - amount))),
                Math.Max(0, (int)Math.Round(color.B * (1F - amount))));
        }

        public static int ColorRef(Color color)
        {
            return color.R | (color.G << 8) | (color.B << 16);
        }

        /// <summary>The caption look: uppercase with a thin space between the letters.</summary>
        public static string Tracked(string text)
        {
            string upper = text.ToUpperInvariant();
            StringBuilder spaced = new StringBuilder(upper.Length * 2);
            for (int i = 0; i < upper.Length; i++)
            {
                if (i > 0) spaced.Append('\u2009');
                spaced.Append(upper[i]);
            }
            return spaced.ToString();
        }

        /// <summary>A rounded rectangle path. The radius is the corner radius in pixels.</summary>
        public static GraphicsPath Round(RectangleF bounds, float radius)
        {
            float d = Math.Min(radius * 2F, Math.Min(bounds.Width, bounds.Height));
            if (d < 0.5F) d = 0.5F;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180F, 90F);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270F, 90F);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0F, 90F);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90F, 90F);
            path.CloseFigure();
            return path;
        }

        public static void Fill(Graphics g, GraphicsPath path, Color color)
        {
            using (SolidBrush brush = new SolidBrush(color)) g.FillPath(brush, path);
        }

        public static void FillRect(Graphics g, RectangleF bounds, float radius, Color color)
        {
            using (GraphicsPath path = Round(bounds, radius))
            using (SolidBrush brush = new SolidBrush(color)) g.FillPath(brush, path);
        }

        public static void Stroke(Graphics g, GraphicsPath path, Color color, float width)
        {
            using (Pen pen = new Pen(color, width))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawPath(pen, path);
            }
        }

        /// <summary>Long single tokens (a path, a command line) have no spaces for
        /// TextRenderer to break on: measure, then break at the last separator that fits.</summary>
        public static string WrapMono(string text, Font font, int width)
        {
            if (string.IsNullOrEmpty(text) || width < 10) return text;
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            StringBuilder wrapped = new StringBuilder();
            bool wroteLine = false;
            foreach (string raw in lines)
            {
                if (wroteLine) wrapped.Append("\r\n");
                wroteLine = true;
                string rest = raw;
                bool first = true;
                while (rest.Length > 0)
                {
                    if (!first) wrapped.Append("\r\n");
                    first = false;
                    if (Measure(rest, font) <= width)
                    {
                        wrapped.Append(rest);
                        break;
                    }
                    int fit = rest.Length - 1;
                    while (fit > 0 && Measure(rest.Substring(0, fit), font) > width) fit--;
                    if (fit < 1) fit = 1;
                    int cut = -1;
                    for (int i = fit; i > Math.Max(0, fit / 2); i--)
                    {
                        char c = rest[i - 1];
                        if (c == '\\' || c == '/' || c == ' ' || c == '&') { cut = i; break; }
                    }
                    if (cut < 1) cut = fit;
                    wrapped.Append(rest.Substring(0, cut).TrimEnd());
                    rest = rest.Substring(cut).TrimStart();
                }
            }
            return wrapped.ToString();
        }

        public static int Measure(string text, Font font)
        {
            return TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding).Width;
        }

        public static string ForHumans(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            try
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrEmpty(home) &&
                    path.StartsWith(home, StringComparison.OrdinalIgnoreCase))
                {
                    return "%LOCALAPPDATA%" + path.Substring(home.Length);
                }
            }
            catch (Exception) { }
            return path;
        }

        /// <summary>A 32x32 icon drawn in memory: a blue X, no file beside the exe.</summary>
        public static Icon MakeIcon()
        {
            using (Bitmap bitmap = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (SolidBrush glow = new SolidBrush(Color.FromArgb(70, Accent)))
                    {
                        g.FillEllipse(glow, 3, 3, 26, 26);
                    }
                    using (Pen pen = new Pen(Accent, 3F))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        g.DrawLine(pen, 8, 8, 24, 24);
                        g.DrawLine(pen, 24, 8, 8, 24);
                    }
                }
                IntPtr handle = bitmap.GetHicon();
                try
                {
                    using (Icon borrowed = Icon.FromHandle(handle))
                    {
                        return (Icon)borrowed.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(handle);
                }
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr handle);
    }

    /// <summary>The faces the window uses: Segoe UI, with Segoe UI Semibold for headings
    /// when the machine has it. No font file is shipped.</summary>
    sealed class UiFonts : IDisposable
    {
        public readonly Font Body;
        public readonly Font Label;
        public readonly Font Note;
        public readonly Font Hint;
        public readonly Font CardTitle;
        public readonly Font Hero;
        public readonly Font Play;
        public readonly Font Chip;
        public readonly Font Link;
        public readonly Font Brand;
        public readonly Font Micro;
        public readonly Font Mono;

        static FontFamily _semibold;

        public UiFonts()
        {
            Body = Make(9F, FontStyle.Regular, false);
            Label = Make(9.5F, FontStyle.Bold, true);
            Note = Make(8.5F, FontStyle.Regular, false);
            Hint = Make(9F, FontStyle.Italic, false);
            CardTitle = Make(11F, FontStyle.Bold, true);
            Hero = Make(20F, FontStyle.Bold, true);
            Play = Make(12F, FontStyle.Bold, false);
            Chip = Make(9F, FontStyle.Bold, true);
            Link = Make(9F, FontStyle.Regular, false);
            Brand = Make(12F, FontStyle.Bold, false);
            Micro = Make(8F, FontStyle.Regular, false);
            try
            {
                Mono = new Font("Consolas", 9F, FontStyle.Regular, GraphicsUnit.Point);
            }
            catch (Exception)
            {
                Mono = new Font(FontFamily.GenericMonospace, 9F, FontStyle.Regular, GraphicsUnit.Point);
            }
        }

        static Font Make(float size, FontStyle style, bool semibold)
        {
            try
            {
                if (semibold)
                {
                    if (_semibold == null)
                    {
                        foreach (FontFamily family in FontFamily.Families)
                        {
                            if (string.Equals(family.Name, "Segoe UI Semibold", StringComparison.OrdinalIgnoreCase))
                            {
                                _semibold = family;
                                break;
                            }
                        }
                        if (_semibold == null) _semibold = FontFamily.GenericSansSerif;
                    }
                    return new Font(_semibold, size, FontStyle.Regular, GraphicsUnit.Point);
                }
                return new Font("Segoe UI", size, style, GraphicsUnit.Point);
            }
            catch (Exception)
            {
                try { return new Font("Segoe UI", size, style, GraphicsUnit.Point); }
                catch (Exception) { return new Font(SystemFonts.MessageBoxFont.FontFamily, size, style, GraphicsUnit.Point); }
            }
        }

        public void Dispose()
        {
            Font[] all = new Font[] { Body, Label, Note, Hint, CardTitle, Hero, Play, Chip, Link, Brand, Micro, Mono };
            foreach (Font font in all)
            {
                try { font.Dispose(); }
                catch (Exception) { }
            }
        }
    }

    /// <summary>A section card: a rounded 10px panel with a vertical gradient, one hairline
    /// border, a tracked title and an accent bar. Its rows are painted by SectionCard and its
    /// combos sit on the same gradient, so nothing rectangular shows through.</summary>
    class NeonPanel : Panel
    {
        public string Title;
        public string Hint;
        public UiFonts Type;
        public int Radius = 10;

        public int ContentTop { get; private set; }
        int _titleH;
        int _titleBottom;
        int _barY;
        int _hintTop;
        int _hintH;

        public NeonPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            DoubleBuffered = true;
            ForeColor = Theme.Text;
            Margin = new Padding(0);
        }

        public Color CardColorAt(int y)
        {
            float t = Height <= 0 ? 0F : Math.Max(0F, Math.Min(1F, y / (float)Height));
            return Theme.Blend(Theme.CardTop, Theme.CardBottom, t);
        }

        protected void Chrome(int width)
        {
            int wrap = Math.Max(20, width - 36);
            string title = string.IsNullOrEmpty(Title) ? "Ag" : Theme.Tracked(Title);
            _titleH = Type == null
                ? 0
                : TextRenderer.MeasureText(title, Type.CardTitle, new Size(wrap, 2000),
                    TextFormatFlags.NoPadding).Height;
            _titleBottom = 14 + _titleH;
            _barY = _titleBottom + 6;
            _hintTop = _barY + 8;
            _hintH = 0;
            if (Type != null && !string.IsNullOrEmpty(Hint))
            {
                _hintH = TextRenderer.MeasureText(Hint, Type.Hint, new Size(wrap, 4000),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height;
                ContentTop = _hintTop + _hintH + 22;
            }
            else
            {
                ContentTop = _titleBottom + 20;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Chrome(Width);

            RectangleF fill = new RectangleF(0F, 0F, Width, Height);
            using (GraphicsPath path = Theme.Round(fill, Radius))
            {
                using (LinearGradientBrush brush = new LinearGradientBrush(
                    new RectangleF(0F, 0F, Math.Max(1, Width), Math.Max(1, Height)),
                    Theme.CardTop, Theme.CardBottom, 90F))
                {
                    g.FillPath(brush, path);
                }
            }
            using (GraphicsPath edge = Theme.Round(new RectangleF(0.5F, 0.5F, Math.Max(1F, Width - 1F), Math.Max(1F, Height - 1F)), Radius))
            {
                Theme.Stroke(g, edge, Theme.CardBorder, 1F);
            }

            if (Type == null || string.IsNullOrEmpty(Title)) return;
            Rectangle titleRect = new Rectangle(18, 14, Math.Max(0, Width - 36), _titleH);
            TextRenderer.DrawText(g, Theme.Tracked(Title), Type.CardTitle, titleRect, Theme.Accent,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            using (SolidBrush bar = new SolidBrush(Theme.Accent))
            {
                g.FillRectangle(bar, 18, _barY, 40, 2);
            }
            if (!string.IsNullOrEmpty(Hint))
            {
                Rectangle hintRect = new Rectangle(18, _hintTop, Math.Max(0, Width - 36), _hintH);
                TextRenderer.DrawText(g, Hint, Type.Hint, hintRect, Theme.Muted,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak |
                    TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping);
            }
        }
    }

    enum NeonButtonKind
    {
        Primary,
        Outline,
        Chip
    }

    /// <summary>A flat button that paints its own rounded fill, border and text: a gradient
    /// primary, an outlined secondary or a pill chip. The square client corners are filled
    /// with the window gradient at the button's own y, so no box shows around the curve.</summary>
    sealed class NeonButton : Button
    {
        public NeonButtonKind Kind = NeonButtonKind.Outline;
        public UiFonts Type;
        public Color SurroundColor = Theme.BgLow;
        public bool Selected;
        public int GlowPad;
        public bool Glow;

        bool _hover;
        bool _pressed;

        public NeonButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            BackColor = Theme.BgLow;
            ForeColor = Theme.Text;
            DoubleBuffered = true;
            TabStop = true;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            _pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            _pressed = true;
            Invalidate();
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _pressed = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            using (SolidBrush back = new SolidBrush(SurroundColor))
            {
                g.FillRectangle(back, ClientRectangle);
            }

            int pad = GlowPad;
            if (Glow && pad > 0)
            {
                int grow = Math.Max(0, pad - 2);
                Theme.FillRect(g, new RectangleF(grow, grow,
                    Width - grow * 2, Height - grow * 2), 16F, Theme.Glow);
                Theme.FillRect(g, new RectangleF(pad - 3, pad - 3,
                    Width - (pad - 3) * 2, Height - (pad - 3) * 2), 14F, Color.FromArgb(40, Theme.Accent));
                Theme.FillRect(g, new RectangleF(pad - 1, pad - 1,
                    Width - (pad - 1) * 2, Height - (pad - 1) * 2), 13F, Color.FromArgb(20, Theme.Accent));
            }

            float radius = Kind == NeonButtonKind.Chip ? 16F : 8F;
            RectangleF shape = new RectangleF(pad, pad, Math.Max(1F, Width - pad * 2F), Math.Max(1F, Height - pad * 2F));
            bool enabled = Enabled;

            if (!enabled)
            {
                Theme.FillRect(g, shape, radius, Theme.Darken(Theme.Input, 0.25F));
                using (GraphicsPath edge = Theme.Round(shape, radius))
                {
                    Theme.Stroke(g, edge, Theme.InputBorder, 1F);
                }
                TextRenderer.DrawText(g, Text, TextFont, Rectangle.Round(shape), Theme.Disabled,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                return;
            }

            if (Kind == NeonButtonKind.Primary)
            {
                Color left = _pressed ? Theme.Darken(Theme.Accent, 0.10F) : (_hover ? Theme.Lighten(Theme.Accent, 0.08F) : Theme.Accent);
                Color right = _pressed ? Theme.Darken(Theme.AccentDeep, 0.10F) : (_hover ? Theme.Lighten(Theme.AccentDeep, 0.08F) : Theme.AccentDeep);
                using (GraphicsPath path = Theme.Round(shape, radius))
                {
                    using (LinearGradientBrush brush = new LinearGradientBrush(shape, left, right, 0F))
                    {
                        g.FillPath(brush, path);
                    }
                    using (Pen pen = new Pen(Theme.AccentLight, 1F))
                    {
                        float top = shape.Top + 1F;
                        g.DrawLine(pen, shape.Left + radius, top, shape.Right - radius, top);
                    }
                }
                DrawPlayText(g, shape);
                return;
            }

            bool selected = Kind == NeonButtonKind.Chip && Selected;
            Color fill = selected ? Theme.Selection
                : (_hover ? (Kind == NeonButtonKind.Outline ? Theme.Selection : Theme.SelectionHover) : SurroundColor);
            Color border = selected ? Theme.Accent
                : (_hover ? Color.FromArgb(153, Theme.Accent) : (Kind == NeonButtonKind.Chip ? Theme.CardBorder : Theme.Accent));
            if (_pressed) fill = Theme.Selection;
            Theme.FillRect(g, shape, radius, fill);
            using (GraphicsPath edge = Theme.Round(shape, radius))
            {
                Theme.Stroke(g, edge, border, 1F);
            }
            if (Focused)
            {
                using (GraphicsPath focus = Theme.Round(new RectangleF(shape.X + 2F, shape.Y + 2F,
                    Math.Max(1F, shape.Width - 4F), Math.Max(1F, shape.Height - 4F)), Math.Max(2F, radius - 2F)))
                {
                    Theme.Stroke(g, focus, Color.FromArgb(90, Theme.Accent), 1F);
                }
            }
            Color text = selected || _hover ? Theme.Text : (Kind == NeonButtonKind.Chip ? Theme.Muted : Theme.Text);
            TextRenderer.DrawText(g, Text, TextFont, Rectangle.Round(shape), text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }

        Font TextFont
        {
            get
            {
                if (Type == null) return Font;
                return Kind == NeonButtonKind.Primary ? Type.Play
                    : (Kind == NeonButtonKind.Chip ? Type.Chip : Type.Body);
            }
        }

        void DrawPlayText(Graphics g, RectangleF shape)
        {
            Font font = Type != null ? Type.Play : Font;
            string text = Text;
            Size textSize = TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding);
            int triangle = 11;
            int gap = 10;
            int total = triangle + gap + textSize.Width;
            float x = shape.Left + (shape.Width - total) / 2F;
            float y = shape.Top + shape.Height / 2F;
            using (GraphicsPath arrow = new GraphicsPath())
            {
                arrow.AddPolygon(new PointF[]
                {
                    new PointF(x, y - 6F),
                    new PointF(x + triangle, y),
                    new PointF(x, y + 6F)
                });
                Theme.Fill(g, arrow, Theme.BgDeep);
            }
            Rectangle textRect = new Rectangle((int)(x + triangle + gap), (int)shape.Top,
                textSize.Width + 4, (int)shape.Height);
            TextRenderer.DrawText(g, text, font, textRect, Theme.BgDeep,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    /// <summary>A DropDownList that paints its own rounded input, chevron and items. The
    /// native list is owner-drawn, so neither the closed box nor the menu is system-white.</summary>
    sealed class NeonCombo : ComboBox
    {
        public Color SurroundColor = Theme.CardBottom;
        bool _hover;

        public NeonCombo()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            DrawMode = DrawMode.OwnerDrawFixed;
            DropDownStyle = ComboBoxStyle.DropDownList;
            FlatStyle = FlatStyle.Flat;
            BackColor = Theme.Input;
            ForeColor = Theme.Text;
            DoubleBuffered = true;
            ItemHeight = 24;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override void OnDropDown(EventArgs e)
        {
            Invalidate();
            base.OnDropDown(e);
        }

        protected override void OnDropDownClosed(EventArgs e)
        {
            Invalidate();
            base.OnDropDownClosed(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush back = new SolidBrush(SurroundColor))
            {
                g.FillRectangle(back, ClientRectangle);
            }
            bool focus = Focused && Enabled;
            Color border = !Enabled ? Theme.InputBorder
                : focus ? Theme.Accent
                : (_hover ? Color.FromArgb(153, Theme.Accent) : Theme.InputBorder);
            RectangleF box = focus
                ? new RectangleF(1F, 1F, Math.Max(1F, Width - 2F), Math.Max(1F, Height - 2F))
                : new RectangleF(0.5F, 0.5F, Math.Max(1F, Width - 1F), Math.Max(1F, Height - 1F));
            using (GraphicsPath path = Theme.Round(box, 6F))
            {
                Theme.Fill(g, path, Theme.Input);
                Theme.Stroke(g, path, border, focus ? 2F : 1F);
            }
            string text = SelectedIndex >= 0 ? GetItemText(Items[SelectedIndex]) : string.Empty;
            Color textColor = Enabled ? Theme.Text : Theme.Disabled;
            Rectangle textRect = new Rectangle(10, 1, Math.Max(0, Width - 38), Math.Max(0, Height - 2));
            TextRenderer.DrawText(g, text, Font, textRect, textColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

            int x = Width - 18;
            int y = Height / 2;
            Color arrowColor = !Enabled ? Theme.Disabled : (focus || _hover ? Theme.Accent : Theme.Muted);
            using (Pen arrow = new Pen(arrowColor, 1.6F))
            {
                arrow.StartCap = LineCap.Round;
                arrow.EndCap = LineCap.Round;
                arrow.LineJoin = LineJoin.Round;
                g.DrawLines(arrow, new PointF[]
                {
                    new PointF(x - 5F, y - 2F),
                    new PointF(x, y + 3F),
                    new PointF(x + 5F, y - 2F)
                });
            }
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Color fill = selected ? Theme.Selection : Theme.Input;
            using (SolidBrush background = new SolidBrush(fill))
            {
                e.Graphics.FillRectangle(background, e.Bounds);
            }
            Rectangle textRect = new Rectangle(e.Bounds.X + 10, e.Bounds.Y,
                Math.Max(0, e.Bounds.Width - 20), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, textRect,
                Enabled ? Theme.Text : Theme.Disabled,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            if (Focused && selected)
            {
                using (Pen pen = new Pen(Theme.Accent, 1F))
                {
                    e.Graphics.DrawRectangle(pen, e.Bounds.X, e.Bounds.Y,
                        Math.Max(0, e.Bounds.Width - 1), Math.Max(0, e.Bounds.Height - 1));
                }
            }
        }
    }

    /// <summary>The tabs: pill-shaped headers painted by hand, no TabControl and no white
    /// page border. Click or Left/Right to switch; the matching page is shown below.</summary>
    sealed class SegmentedTabs : Control
    {
        readonly List<string> _titles = new List<string>();
        int _selected;
        int _hover = -1;

        public UiFonts Type;
        public event EventHandler SelectedIndexChanged;

        public SegmentedTabs()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            DoubleBuffered = true;
            TabStop = true;
            Cursor = Cursors.Hand;
            Size = new Size(120, 36);
        }

        public int Count { get { return _titles.Count; } }

        public int PreferredWidth
        {
            get { return _titles.Count == 0 ? 0 : _titles.Count * 120 + (_titles.Count - 1) * 2; }
        }

        public int SelectedIndex
        {
            get { return _selected; }
            set
            {
                if (value < 0 || value >= _titles.Count) return;
                if (_selected == value) return;
                _selected = value;
                Invalidate();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        public void AddTitle(string title)
        {
            _titles.Add(title ?? string.Empty);
            Width = PreferredWidth;
            Invalidate();
        }

        Rectangle Pill(int index)
        {
            return new Rectangle(index * 122, 0, 120, Height);
        }

        int IndexAt(int x)
        {
            if (Height <= 0) return -1;
            for (int i = 0; i < _titles.Count; i++)
            {
                if (Pill(i).Contains(x, 0)) return i;
            }
            return -1;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < _titles.Count; i++)
            {
                Rectangle rect = Pill(i);
                bool selected = i == _selected;
                bool hover = i == _hover && !selected;
                if (selected || hover)
                {
                    Theme.FillRect(g, new RectangleF(rect.X, rect.Y, rect.Width, rect.Height), 18F,
                        selected ? Theme.Selection : Theme.SelectionHover);
                }
                if (selected)
                {
                    using (GraphicsPath path = Theme.Round(new RectangleF(rect.X + 0.5F, rect.Y + 0.5F,
                        rect.Width - 1F, rect.Height - 1F), 18F))
                    {
                        Theme.Stroke(g, path, Theme.Accent, 1F);
                    }
                    using (GraphicsPath clip = Theme.Round(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height), 18F))
                    {
                        Region old = g.Clip;
                        g.SetClip(clip, CombineMode.Intersect);
                        using (SolidBrush underline = new SolidBrush(Theme.Accent))
                        {
                            g.FillRectangle(underline, rect.X + 10, rect.Bottom - 2, rect.Width - 20, 2);
                        }
                        g.Clip = old;
                    }
                }
                else if (Focused && i == _selected)
                {
                    using (GraphicsPath path = Theme.Round(new RectangleF(rect.X + 1.5F, rect.Y + 1.5F,
                        rect.Width - 3F, rect.Height - 3F), 17F))
                    {
                        Theme.Stroke(g, path, Color.FromArgb(90, Theme.Accent), 1F);
                    }
                }
                TextRenderer.DrawText(g, _titles[i], Type != null ? Type.Label : Font,
                    new Rectangle(rect.X, rect.Y, rect.Width, rect.Height),
                    selected || hover ? Theme.Text : Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int index = IndexAt(e.X);
            if (index != _hover)
            {
                _hover = index;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hover != -1)
            {
                _hover = -1;
                Invalidate();
            }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            int index = IndexAt(e.X);
            if (index >= 0) SelectedIndex = index;
            base.OnMouseDown(e);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Left || keyData == Keys.Right ||
                keyData == Keys.Home || keyData == Keys.End) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left && _selected > 0) { SelectedIndex = _selected - 1; e.Handled = true; }
            else if (e.KeyCode == Keys.Right && _selected < _titles.Count - 1) { SelectedIndex = _selected + 1; e.Handled = true; }
            else if (e.KeyCode == Keys.Home && _titles.Count > 0) { SelectedIndex = 0; e.Handled = true; }
            else if (e.KeyCode == Keys.End && _titles.Count > 0) { SelectedIndex = _titles.Count - 1; e.Handled = true; }
            base.OnKeyDown(e);
        }
    }

    /// <summary>A scroll host without the system scrollbar: one content panel is moved
    /// under the clip, and a rounded 5px thumb is painted in a 14px gutter at the right edge
    /// when the content is taller than the view. Wheel, thumb drag and the keyboard all move
    /// it. A 40px fade at the bottom makes an overflow read as a deliberate cut.</summary>
    sealed class NeonScroll : Panel
    {
        StackPanel _content;
        int _offset;
        bool _dragging;
        int _dragStartY;
        int _dragStartOffset;
        public const int Reserve = 14;
        public const int FadeHeight = 40;
        const int ThumbWidth = 5;

        public NeonScroll()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            DoubleBuffered = true;
            TabStop = true;
            AutoScroll = false;
        }

        public StackPanel ContentPanel { get { return _content; } }

        public void SetContent(StackPanel content)
        {
            if (_content != null)
            {
                Controls.Remove(_content);
                _content.Dispose();
            }
            _content = content;
            if (_content == null) return;
            Controls.Add(_content);
            _content.SizeChanged += delegate
            {
                Clamp();
                Invalidate();
            };
            Relayout();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Relayout();
            Invalidate();
        }

        public void Relayout()
        {
            if (_content == null) return;
            int width = Math.Max(20, ClientSize.Width - Reserve);
            int height = _content.Stack(width);
            _content.SetBounds(0, -_offset, width, height);
            Clamp();
            Invalidate();
        }

        int MaxOffset
        {
            get
            {
                if (_content == null) return 0;
                return Math.Max(0, _content.Height - ClientSize.Height);
            }
        }

        public bool CanScroll
        {
            get { return MaxOffset > 0; }
        }

        void Clamp()
        {
            if (_content == null) return;
            int max = MaxOffset;
            if (_offset > max) _offset = max;
            if (_offset < 0) _offset = 0;
            if (_content.Top != -_offset) _content.Top = -_offset;
        }

        public void ScrollTo(int offset)
        {
            if (_content == null) return;
            int max = MaxOffset;
            _offset = Math.Max(0, Math.Min(max, offset));
            _content.Top = -_offset;
            Invalidate();
        }

        public void WheelBy(int delta)
        {
            if (_content == null || MaxOffset <= 0) return;
            int lines = SystemInformation.MouseWheelScrollLines;
            int step;
            if (lines < 1) step = Math.Max(40, ClientSize.Height - 60);
            else step = lines * 40;
            int notches = delta == 0 ? 0 : (delta > 0 ? 1 : -1);
            ScrollTo(_offset - notches * step);
        }

        static readonly Color TrackColor = Color.FromArgb(120, 0x12, 0x28, 0x3A);
        static readonly Color ThumbColor = Color.FromArgb(130, 0x22, 0xB8, 0xFF);

        Rectangle Thumb
        {
            get
            {
                int viewport = ClientSize.Height;
                int total = _content == null ? 0 : _content.Height;
                if (total <= viewport || viewport <= 20) return Rectangle.Empty;
                int trackTop = 4;
                int trackHeight = Math.Max(1, viewport - 8);
                int thumbHeight = Math.Max(30, (int)((long)trackHeight * viewport / total));
                int max = Math.Max(1, total - viewport);
                int y = trackTop + (int)((long)(trackHeight - thumbHeight) * _offset / max);
                return new Rectangle(Width - 10, y, ThumbWidth, thumbHeight);
            }
        }

        Rectangle HitArea
        {
            get
            {
                Rectangle thumb = Thumb;
                if (thumb.IsEmpty) return Rectangle.Empty;
                return new Rectangle(Width - Reserve, 0, Reserve, Height);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (_content == null || MaxOffset <= 0) return;
            int trackTop = 4;
            int trackHeight = Math.Max(1, Height - 8);
            // The fade covers the gutter too; the content panel and its cards paint the same
            // ramp over their own pixels, so the whole width darkens as one.
            using (LinearGradientBrush fade = new LinearGradientBrush(
                new Rectangle(0, Height - FadeHeight, 1, FadeHeight),
                Color.FromArgb(0, Theme.BgLow), Color.FromArgb(255, Theme.BgLow), 90F))
            {
                g.FillRectangle(fade, Width - Reserve, Height - FadeHeight, Reserve, FadeHeight);
            }
            Theme.FillRect(g, new RectangleF(Width - 10, trackTop, ThumbWidth, trackHeight), 2.5F, TrackColor);
            Rectangle thumb = Thumb;
            if (thumb.IsEmpty) return;
            Theme.FillRect(g, new RectangleF(thumb.X, thumb.Y, thumb.Width, thumb.Height), 2.5F, ThumbColor);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            Rectangle hit = HitArea;
            if (!hit.IsEmpty && hit.Contains(e.Location) && Thumb.Contains(e.Location))
            {
                _dragging = true;
                _dragStartY = e.Y;
                _dragStartOffset = _offset;
                Capture = true;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Rectangle hit = HitArea;
            Cursor = (!hit.IsEmpty && hit.Contains(e.Location)) ? Cursors.SizeNS : Cursors.Default;
            if (_dragging)
            {
                int viewport = ClientSize.Height;
                Rectangle thumb = Thumb;
                int travel = Math.Max(1, viewport - 8 - thumb.Height);
                int max = MaxOffset;
                int delta = e.Y - _dragStartY;
                ScrollTo(_dragStartOffset + (int)((long)delta * max / travel));
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_dragging)
            {
                _dragging = false;
                Capture = false;
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (!_dragging) Cursor = Cursors.Default;
            base.OnMouseLeave(e);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Up || keyData == Keys.Down || keyData == Keys.PageUp ||
                keyData == Keys.PageDown || keyData == Keys.Home || keyData == Keys.End)
                return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            int page = Math.Max(40, ClientSize.Height - 60);
            if (e.KeyCode == Keys.PageDown) { ScrollTo(_offset + page); e.Handled = true; }
            else if (e.KeyCode == Keys.PageUp) { ScrollTo(_offset - page); e.Handled = true; }
            else if (e.KeyCode == Keys.Down) { ScrollTo(_offset + 40); e.Handled = true; }
            else if (e.KeyCode == Keys.Up) { ScrollTo(_offset - 40); e.Handled = true; }
            else if (e.KeyCode == Keys.End) { ScrollTo(MaxOffset); e.Handled = true; }
            else if (e.KeyCode == Keys.Home) { ScrollTo(0); e.Handled = true; }
            if (e.Handled) e.SuppressKeyPress = true;
            base.OnKeyDown(e);
        }
    }

    interface IStackItem
    {
        int MeasureWidth(int width);
    }

    /// <summary>Stacks cards vertically and reports the total height: the one panel a
    /// NeonScroll moves.</summary>
    sealed class StackPanel : Panel
    {
        public int Gap = 14;
        bool _stacking;

        public StackPanel()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor |
                     ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Transparent;
        }

        public int Stack(int width)
        {
            if (_stacking) return Height;
            _stacking = true;
            try
            {
                int y = 0;
                foreach (Control child in Controls)
                {
                    IStackItem item = child as IStackItem;
                    int height = item != null ? item.MeasureWidth(width) : child.Height;
                    child.SetBounds(0, y, width, height);
                    y += height + Gap;
                }
                Height = Math.Max(0, y - Gap);
            }
            finally
            {
                _stacking = false;
            }
            return Height;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            NeonScroll scroll = Parent as NeonScroll;
            if (scroll == null || !scroll.CanScroll) return;
            int fadeTop = scroll.ClientSize.Height - NeonScroll.FadeHeight - Top;
            int top = Math.Max(0, fadeTop);
            int bottom = Math.Min(Height, fadeTop + NeonScroll.FadeHeight);
            if (bottom <= top) return;
            using (LinearGradientBrush fade = new LinearGradientBrush(
                new Rectangle(0, fadeTop, 1, NeonScroll.FadeHeight),
                Color.FromArgb(0, Theme.BgLow), Color.FromArgb(255, Theme.BgLow), 90F))
            {
                e.Graphics.FillRectangle(fade, 0, top, Width, bottom - top);
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (!_stacking && Width > 0) Stack(Width);
        }
    }

    /// <summary>One section's rows: the combos are real NeonCombos, the labels and notes are
    /// painted straight onto the card's gradient. The card measures itself at the width the
    /// scroll gives it, so wrapping and the scroll height are always right.</summary>
    sealed class SectionCard : NeonPanel, IStackItem
    {
        sealed class Slot
        {
            public Row Row;
            public NeonCombo Combo;
            public int ComboY;
            public int ComboH;
            public int LabelY;
            public int NoteY;
            public int NoteH;
        }

        readonly List<Slot> _slots = new List<Slot>();
        readonly UiFonts _type;
        int _measuredWidth = -1;

        public SectionCard(Section section, UiFonts type, Func<Row, NeonCombo> makeCombo)
        {
            _type = type;
            Type = type;
            Title = section.Title;
            Hint = section.Hint;
            Radius = 10;
            foreach (Row row in section.Rows)
            {
                NeonCombo combo = makeCombo(row);
                combo.Width = 250;
                Controls.Add(combo);
                _slots.Add(new Slot { Row = row, Combo = combo });
            }
        }

        public int MeasureWidth(int width)
        {
            if (width < 80) width = 80;
            if (Width != width) Width = width;
            Rebuild(width);
            return Height;
        }

        void Rebuild(int width)
        {
            if (width <= 0) return;
            Chrome(width);
            const int left = 18;
            const int labelH = 18;
            const int rowGap = 10;
            const int comboH = 30;
            int comboX = width - 16 - 250;
            int noteWidth = Math.Max(20, comboX - left - 16);
            int y = ContentTop;
            foreach (Slot slot in _slots)
            {
                slot.LabelY = y;
                slot.NoteY = y + labelH;
                slot.NoteH = string.IsNullOrEmpty(slot.Row.Note)
                    ? 0
                    : Math.Max(16, TextRenderer.MeasureText(slot.Row.Note, _type.Note,
                        new Size(noteWidth, 4000), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height);
                slot.ComboY = y + (labelH - comboH) / 2;
                slot.ComboH = comboH;
                slot.Combo.SetBounds(comboX, slot.ComboY, 250, comboH);
                y = slot.NoteY + slot.NoteH + rowGap;
            }
            // Every card ends 16px under the last note (or under the title when it has no rows).
            int total = (_slots.Count == 0 ? ContentTop : y) + 16;
            if (Height != total) Height = total;
            foreach (Slot slot in _slots)
            {
                slot.Combo.SurroundColor = CardColorAt(slot.Combo.Top + slot.Combo.Height / 2);
            }
            _measuredWidth = width;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_measuredWidth != Width) Rebuild(Width);
            Graphics g = e.Graphics;
            const int left = 18;
            int comboX = Width - 16 - 250;
            int labelWidth = Math.Max(20, comboX - left - 16);
            foreach (Slot slot in _slots)
            {
                TextRenderer.DrawText(g, slot.Row.Label, _type.Label,
                    new Rectangle(left, slot.LabelY, labelWidth, 18),
                    Theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                if (slot.NoteH > 0)
                {
                    TextRenderer.DrawText(g, slot.Row.Note, _type.Note,
                        new Rectangle(left, slot.NoteY, Math.Max(20, comboX - left - 16), slot.NoteH),
                        Theme.Muted,
                        TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak |
                        TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping);
                }
            }

            // The viewport's bottom fade lies over the card as well. Cards paint their own
            // slice of the same ramp; the stack and scroll paint the gaps and the gutter.
            int above = 0;
            Control parent = Parent;
            while (parent != null && !(parent is NeonScroll))
            {
                above += parent.Top;
                parent = parent.Parent;
            }
            NeonScroll scroll = parent as NeonScroll;
            if (scroll == null || !scroll.CanScroll) return;
            int cardTop = above + Top;
            int fadeTop = scroll.ClientSize.Height - NeonScroll.FadeHeight - cardTop;
            int top = Math.Max(0, fadeTop);
            int bottom = Math.Min(Height, fadeTop + NeonScroll.FadeHeight);
            if (bottom <= top) return;
            using (GraphicsPath clip = Theme.Round(new RectangleF(0F, 0F, Width, Height), Radius))
            {
                Region old = g.Clip;
                g.SetClip(clip, CombineMode.Intersect);
                using (LinearGradientBrush fade = new LinearGradientBrush(
                    new Rectangle(0, fadeTop, 1, NeonScroll.FadeHeight),
                    Color.FromArgb(0, Theme.BgLow), Color.FromArgb(255, Theme.BgLow), 90F))
                {
                    g.FillRectangle(fade, 0, top, Width, bottom - top);
                }
                g.Clip = old;
            }
        }
    }

    /// <summary>The 46px brand strip: STARX · PRE-FLIGHT on the left, the game folder and
    /// the Change link on the right, over its own gradient and a 1px bottom edge.</summary>
    sealed class HeaderStrip : Control
    {
        public UiFonts Type;
        public string Folder = "";
        public bool FolderOk;
        public event EventHandler ChangeClicked;

        Rectangle _change;
        bool _hover;

        public HeaderStrip()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.BgDeep;
            DoubleBuffered = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (LinearGradientBrush brush = new LinearGradientBrush(
                new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height)),
                Theme.HeaderTop, Theme.HeaderBottom, 90F))
            {
                g.FillRectangle(brush, ClientRectangle);
            }
            using (SolidBrush edge = new SolidBrush(Theme.CardBorder))
            {
                g.FillRectangle(edge, 0, Height - 1, Width, 1);
            }

            Font brand = Type != null ? Type.Brand : Font;
            Font micro = Type != null ? Type.Micro : Font;
            string brandText = Theme.Tracked("STARX");
            int brandWidth = Theme.Measure(brandText, brand);
            TextRenderer.DrawText(g, brandText, brand,
                new Rectangle(18, 0, brandWidth + 4, Height), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            int x = 18 + brandWidth + 9;
            TextRenderer.DrawText(g, "\u00B7", micro,
                new Rectangle(x, 0, 8, Height), Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            x += 11;
            TextRenderer.DrawText(g, Theme.Tracked("PRE-FLIGHT"), micro,
                new Rectangle(x, 0, 200, Height), Theme.Accent,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            Font link = Type != null ? Type.Label : Font;
            string change = "Change";
            int changeWidth = Theme.Measure(change, link);
            _change = new Rectangle(Width - 18 - changeWidth - 8, 0, changeWidth + 8, Height);
            Font small = Type != null ? Type.Note : Font;
            int pathRight = _change.Left - 14;
            int pathLeft = x + Theme.Measure(Theme.Tracked("PRE-FLIGHT"), micro) + 40;
            int pathWidth = Math.Max(0, pathRight - pathLeft);
            string path = ShowPath(Folder, small, pathWidth);
            TextRenderer.DrawText(g, path, small,
                new Rectangle(pathLeft, 0, pathWidth, Height),
                FolderOk ? Theme.Muted : Theme.Text,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, change, link,
                new Rectangle(_change.X + 4, 0, _change.Width - 4, Height), Theme.Accent,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (_hover)
            {
                int underlineY = Height / 2 + link.Height / 2 + 2;
                using (SolidBrush underline = new SolidBrush(Theme.Accent))
                {
                    g.FillRectangle(underline, _change.X + 4, underlineY, _change.Width - 4, 1);
                }
            }
        }

        static string ShowPath(string path, Font font, int width)
        {
            if (string.IsNullOrEmpty(path)) return "No game folder";
            if (width <= 20) return string.Empty;
            if (Theme.Measure(path, font) <= width) return path;
            string[] parts = path.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return path;
            string tail = parts[parts.Length - 1];
            for (int take = 1; take < parts.Length; take++)
            {
                string candidate = "\u2026\\" + string.Join("\\", parts, parts.Length - take, take);
                if (Theme.Measure(candidate, font) > width) break;
                tail = candidate;
            }
            return tail;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool hover = _change.Contains(e.Location);
            Cursor = hover ? Cursors.Hand : Cursors.Default;
            if (hover != _hover)
            {
                _hover = hover;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hover)
            {
                _hover = false;
                Cursor = Cursors.Default;
                Invalidate();
            }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && _change.Contains(e.Location))
            {
                if (ChangeClicked != null) ChangeClicked(this, EventArgs.Empty);
            }
            base.OnMouseUp(e);
        }
    }

    /// <summary>"Ready to play" and the 64px accent underline, on the window gradient.</summary>
    sealed class HeroStrip : Control
    {
        public UiFonts Type;

        public HeroStrip()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            DoubleBuffered = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Type == null) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            string text = "Ready to play";
            Font hero = Type.Hero;
            FontFamily family = hero.FontFamily;
            FontStyle style = hero.Style;
            float em = Math.Max(1F, family.GetEmHeight(style));
            float px = hero.Size * g.DpiY / 72F;
            float ascent = family.GetCellAscent(style) * px / em;
            float descent = family.GetCellDescent(style) * px / em;
            int baseline = 56;
            int top = (int)Math.Round(baseline - ascent);
            int height = (int)Math.Ceiling(ascent + descent);
            TextRenderer.DrawText(g, text, hero,
                new Rectangle(16, top, Math.Max(10, Width - 32), height), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.NoPadding);
            using (SolidBrush underline = new SolidBrush(Theme.Accent))
            {
                g.FillRectangle(underline, 16, baseline + (int)Math.Ceiling(descent) + 3, 56, 2);
            }
        }
    }

    /// <summary>The status footer: a 6px accent dot and one muted line; an error is the same
    /// white as body text, never red.</summary>
    sealed class FooterStatus : Control
    {
        public UiFonts Type;
        string _text = "";
        bool _error;

        public FooterStatus()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            DoubleBuffered = true;
        }

        public void Set(string text, bool error)
        {
            _text = text ?? string.Empty;
            _error = error;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Type == null) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int center = Height / 2;
            using (SolidBrush dot = new SolidBrush(_error ? Theme.Text : Theme.Accent))
            {
                g.FillEllipse(dot, 16, center - 3, 6, 6);
            }
            if (_error)
            {
                using (SolidBrush halo = new SolidBrush(Color.FromArgb(60, Theme.Text)))
                {
                    g.FillEllipse(halo, 14, center - 5, 10, 10);
                }
            }
            TextRenderer.DrawText(g, _text, Type.Note,
                new Rectangle(30, 0, Math.Max(0, Width - 46), Height),
                _error ? Theme.Text : Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    /// <summary>Ghost links on one right-aligned line, separated by a dot.</summary>
    sealed class LinkStrip : Control
    {
        sealed class Item
        {
            public string Text;
            public string Tip;
            public EventHandler Click;
        }

        readonly List<Item> _items = new List<Item>();
        public UiFonts Type;
        public ToolTip Tips;
        int _hover = -1;
        bool _measuring;

        public LinkStrip()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
        }

        public void Add(string text, EventHandler click, string tip)
        {
            _items.Add(new Item { Text = text, Click = click, Tip = tip });
            Invalidate();
        }

        List<Rectangle> MeasureLinks()
        {
            List<Rectangle> rects = new List<Rectangle>();
            if (Type == null) return rects;
            int gap = 8;
            int dot = Theme.Measure("\u00B7", Type.Note);
            int total = 0;
            for (int i = 0; i < _items.Count; i++)
            {
                total += Theme.Measure(_items[i].Text, Type.Link);
                if (i > 0) total += gap * 2 + dot;
            }
            int x = Math.Max(0, Width - total);
            for (int i = 0; i < _items.Count; i++)
            {
                int width = Theme.Measure(_items[i].Text, Type.Link);
                rects.Add(new Rectangle(x, 0, width, Height));
                x += width;
                if (i < _items.Count - 1) x += gap + dot + gap;
            }
            return rects;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Type == null) return;
            Graphics g = e.Graphics;
            List<Rectangle> rects = MeasureLinks();
            for (int i = 0; i < rects.Count; i++)
            {
                if (i > 0)
                {
                    int dotX = rects[i - 1].Right + 8;
                    TextRenderer.DrawText(g, "\u00B7", Type.Note,
                        new Rectangle(dotX, 0, Theme.Measure("\u00B7", Type.Note) + 2, Height), Theme.Muted,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
                TextRenderer.DrawText(g, _items[i].Text, Type.Link, rects[i],
                    i == _hover ? Theme.Text : Theme.Muted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_measuring) return;
            _measuring = true;
            try
            {
                List<Rectangle> rects = MeasureLinks();
                int hover = -1;
                for (int i = 0; i < rects.Count; i++)
                {
                    if (rects[i].Contains(e.Location)) { hover = i; break; }
                }
                if (hover != _hover)
                {
                    _hover = hover;
                    if (Tips != null)
                    {
                        if (hover >= 0) Tips.SetToolTip(this, _items[hover].Tip);
                        else Tips.SetToolTip(this, string.Empty);
                    }
                    Invalidate();
                }
            }
            finally
            {
                _measuring = false;
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hover != -1)
            {
                _hover = -1;
                if (Tips != null) Tips.SetToolTip(this, string.Empty);
                Invalidate();
            }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            List<Rectangle> rects = MeasureLinks();
            for (int i = 0; i < rects.Count; i++)
            {
                if (rects[i].Contains(e.Location))
                {
                    if (_items[i].Click != null) _items[i].Click(this, EventArgs.Empty);
                    return;
                }
            }
            base.OnMouseDown(e);
        }
    }

    /// <summary>A bare text link, optionally with a chevron: the Details disclosure.</summary>
    sealed class GhostLink : Control
    {
        public UiFonts Type;
        public bool Chevron;
        public bool Expanded;
        public event EventHandler Activate;
        bool _hover;

        public GhostLink()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public static int WidthFor(string text, Font font)
        {
            return Theme.Measure(text, font) + 26;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Type == null) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color color = _hover ? Theme.Text : Theme.Muted;
            Rectangle textRect = new Rectangle(0, 0, Math.Max(0, Width - (Chevron ? 16 : 0)), Height);
            TextRenderer.DrawText(g, Text, Type.Link, textRect, color,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (Focused)
            {
                int width = Math.Min(textRect.Width, Theme.Measure(Text, Type.Link));
                using (SolidBrush underline = new SolidBrush(Theme.Accent))
                {
                    g.FillRectangle(underline, 0, Height / 2 + Type.Link.Height / 2 - 1, width, 1);
                }
            }
            if (Chevron)
            {
                int x = Width - 10;
                int y = Height / 2 + (Expanded ? 2 : -1);
                using (Pen pen = new Pen(_hover || Expanded ? Theme.Accent : Theme.Muted, 1.4F))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    if (Expanded)
                    {
                        g.DrawLines(pen, new PointF[]
                        {
                            new PointF(x - 4F, y + 2F),
                            new PointF(x, y - 2F),
                            new PointF(x + 4F, y + 2F)
                        });
                    }
                    else
                    {
                        g.DrawLines(pen, new PointF[]
                        {
                            new PointF(x - 4F, y - 2F),
                            new PointF(x, y + 2F),
                            new PointF(x + 4F, y - 2F)
                        });
                    }
                }
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && Activate != null) Activate(this, EventArgs.Empty);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Enter || keyData == Keys.Space) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                if (Activate != null) Activate(this, EventArgs.Empty);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            base.OnKeyDown(e);
        }
    }

    /// <summary>The Details disclosure: a 120px input-coloured box with the settings path and
    /// command line in monospace, wrapped by hand and clipped vertically. No scrollbars.</summary>
    sealed class DetailsPane : Control
    {
        public UiFonts Type;
        string _body = "";
        string _wrapped = "";
        int _wrappedFor = -1;

        public DetailsPane()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            DoubleBuffered = true;
            Height = 120;
        }

        public string Body
        {
            get { return _body; }
            set
            {
                _body = value ?? string.Empty;
                _wrappedFor = -1;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Type == null) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF box = new RectangleF(0.5F, 0.5F, Math.Max(1F, Width - 1F), Math.Max(1F, Height - 1F));
            using (GraphicsPath path = Theme.Round(box, 8F))
            {
                Theme.Fill(g, path, Theme.Input);
                Theme.Stroke(g, path, Theme.InputBorder, 1F);
            }
            Rectangle inner = new Rectangle(12, 10, Math.Max(10, Width - 24), Math.Max(10, Height - 20));
            if (_wrappedFor != inner.Width)
            {
                _wrapped = Theme.WrapMono(_body, Type.Mono, inner.Width);
                _wrappedFor = inner.Width;
            }
            Region old = g.Clip;
            g.SetClip(inner);
            TextRenderer.DrawText(g, _wrapped, Type.Mono, inner, Theme.PreviewText,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding |
                TextFormatFlags.PreserveGraphicsClipping);
            g.Clip = old;
        }
    }

    /// <summary>The preset chips under "Start from".</summary>
    sealed class PresetRow : Panel
    {
        readonly UiFonts _type;
        readonly List<NeonButton> _chips = new List<NeonButton>();

        public PresetRow(UiFonts type)
        {
            _type = type;
            SetStyle(ControlStyles.SupportsTransparentBackColor |
                     ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Transparent;
            Height = 40;
        }

        public void AddChip(string title, EventHandler click)
        {
            NeonButton chip = new NeonButton();
            chip.Type = _type;
            chip.Kind = NeonButtonKind.Chip;
            chip.Text = title;
            chip.Size = new Size(120, 32);
            chip.Click += click;
            _chips.Add(chip);
            Controls.Add(chip);
            LayoutChips();
        }

        public void SetSelected(string title)
        {
            foreach (NeonButton chip in _chips)
            {
                chip.Selected = chip.Text == title;
                chip.Invalidate();
            }
        }

        void LayoutChips()
        {
            int x = Theme.Measure("Start from", _type.Note) + 16;
            foreach (NeonButton chip in _chips)
            {
                chip.Location = new Point(x, 4);
                x += 120 + 8;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            TextRenderer.DrawText(e.Graphics, "Start from", _type.Note,
                new Rectangle(0, 10, Math.Max(0, Width), 20), Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutChips();
        }
    }

    /// <summary>Play, Play from the captured spot and the Details disclosure on one line.</summary>
    sealed class PlayRow : Panel
    {
        public readonly NeonButton Play;
        public readonly NeonButton Spot;
        public readonly GhostLink Details;

        public PlayRow(UiFonts type)
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor |
                     ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Transparent;
            Height = 62;

            Play = new NeonButton();
            Play.Type = type;
            Play.Kind = NeonButtonKind.Primary;
            Play.Text = "PLAY";
            Play.Glow = true;
            Play.GlowPad = 8;
            Play.Size = new Size(216, 62);
            Play.Location = new Point(0, 0);
            Controls.Add(Play);

            Spot = new NeonButton();
            Spot.Type = type;
            Spot.Kind = NeonButtonKind.Outline;
            Spot.Text = "Play from the captured spot";
            Spot.Size = new Size(240, 46);
            Controls.Add(Spot);

            Details = new GhostLink();
            Details.Type = type;
            Details.Text = "Details";
            Details.Chevron = true;
            Details.Size = new Size(104, 24);
            Controls.Add(Details);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Spot == null || Details == null) return;
            Spot.Location = new Point(216 + 8, 8);
            Details.Location = new Point(Math.Max(0, Width - 104), 20);
        }
    }

    // --------------------------------------------------------------------------------------
    // The program: the window, or one of the two silent checks.
    // --------------------------------------------------------------------------------------
    static class Program
    {
        // One window per session: a second panel would race the first on panel.ini and
        // victory-settings.txt. --print and --write return before this is taken, so they
        // still run beside an open panel.
        const string InstanceName = "StarX.ZLauncher";

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                if (args.Length > 0 && args[0] == "--print")
                {
                    Environment.ExitCode = Print(args);
                    return;
                }
                if (args.Length > 0 && args[0] == "--write")
                {
                    Environment.ExitCode = WriteNow();
                    return;
                }
                System.Threading.Mutex instance;
                if (!TakeInstance(out instance))
                {
                    try
                    {
                        MessageBox.Show("The StarX panel is already open. Close that window first.",
                            "StarX panel", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception)
                    {
                        // a note nobody can show is still a clean exit
                    }
                    Environment.ExitCode = 0;
                    return;
                }
                try
                {
                    Application.Run(new PanelForm());
                }
                finally
                {
                    ReleaseInstance(instance);
                }
            }
            catch (Exception error)
            {
                try
                {
                    MessageBox.Show(error.Message, "StarX panel", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch (Exception)
                {
                    // nothing left to say it with
                }
            }
        }

        static bool TakeInstance(out System.Threading.Mutex instance)
        {
            instance = null;
            try
            {
                bool created;
                System.Threading.Mutex mutex = new System.Threading.Mutex(true, InstanceName, out created);
                instance = mutex;
                if (created) return true;
                bool got;
                try { got = mutex.WaitOne(0); }
                catch (System.Threading.AbandonedMutexException) { got = true; }
                if (got) return true;
                instance = null;
                mutex.Dispose();
                return false;
            }
            catch (Exception)
            {
                // A mutex that cannot be created is not worth refusing to open over.
                return true;
            }
        }

        static void ReleaseInstance(System.Threading.Mutex instance)
        {
            if (instance == null) return;
            try { instance.ReleaseMutex(); }
            catch (Exception) { }
            try { instance.Dispose(); }
            catch (Exception) { }
        }

        /// <summary>--print [file]: the settings text a save would write, and the commands. Writes nothing.</summary>
        static int Print(string[] args)
        {
            string warning;
            Dictionary<string, string> values = Config.LoadValues(out warning);
            // Nothing was edited in this run: the panel's baseline is what it loaded.
            Dictionary<string, string> baseline = new Dictionary<string, string>(values);
            string gameDir = Config.FindGameDir(IniDocument.Read(Config.IniPath).Get("game_dir"));
            StringBuilder sb = new StringBuilder();
            sb.Append("settings file it writes: ").Append(Config.SettingsPath).Append("\r\n");
            sb.Append("game folder: ").Append(string.IsNullOrEmpty(gameDir) ? "(not found)" : gameDir).Append("\r\n");
            if (warning != null) sb.Append("warning: ").Append(warning).Append("\r\n");
            sb.Append("\r\n--- victory-settings.txt ---\r\n");
            try
            {
                // --print writes nothing, panel.ini included: the flag it would read is only
                // passed so the preview matches what a save from the window would write.
                bool heldOwnedAfter;
                IniDocument ini = IniDocument.Read(Config.IniPath);
                SettingsDocument doc = Config.Compose(values, baseline, gameDir,
                    ini.Get(Config.IniHeldOwned) == "1", ini.Get(Config.IniHeldHash), null,
                    out heldOwnedAfter);
                sb.Append(doc == null
                    ? "(nothing changed: a save with no edits writes nothing)\r\n"
                    : doc.ToText());
            }
            catch (Exception error)
            {
                sb.Append("(could not read the file it would merge with: ").Append(error.Message).Append(")\r\n");
            }
            sb.Append("\r\n--- commands ---\r\n").Append(Config.PreviewCommands(gameDir));
            string text = sb.ToString();
            if (args.Length > 1)
            {
                try
                {
                    SettingsDocument.WriteFileAtomic(Path.GetFullPath(args[1]), text);
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine("ZLauncher: could not write " + args[1] + ": " + error.Message);
                    return 1;
                }
            }
            try { Console.Out.Write(text); }
            catch (Exception) { /* a winexe without a console */ }
            return 0;
        }

        /// <summary>--write: the same save the window does on a change, silently.</summary>
        static int WriteNow()
        {
            string warning;
            Dictionary<string, string> values = Config.LoadValues(out warning);
            Dictionary<string, string> baseline = new Dictionary<string, string>(values);
            if (warning != null) Console.Error.WriteLine("ZLauncher: " + warning);
            string gameDir = Config.FindGameDir(IniDocument.Read(Config.IniPath).Get("game_dir"));
            bool wrote;
            string error;
            if (!Config.TryWriteSettings(values, baseline, gameDir, out wrote, out error))
            {
                Console.Error.WriteLine("ZLauncher: " + error);
                return 1;
            }
            try
            {
                Console.Out.WriteLine(wrote
                    ? "wrote " + Config.SettingsPath
                    : "nothing changed: " + Config.SettingsPath + " left as it is");
            }
            catch (Exception) { }
            return 0;
        }
    }

    /// <summary>Routes the wheel to the scroll pane under the cursor, not to the control
    /// with focus (a combo changing under the wheel is not what anyone wants).</summary>
    sealed class WheelRouter : IMessageFilter
    {
        const int WM_MOUSEWHEEL = 0x020A;

        public Func<Point, NeonScroll> Locate;
        public Func<bool> MenuOpen;

        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg != WM_MOUSEWHEEL) return false;
            if (MenuOpen != null && MenuOpen()) return false;
            NeonScroll scroll = Locate != null ? Locate(Cursor.Position) : null;
            if (scroll == null) return false;
            int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
            scroll.WheelBy(delta);
            return true;
        }
    }

    // --------------------------------------------------------------------------------------
    // The window.
    // --------------------------------------------------------------------------------------
    sealed class PanelForm : Form
    {
        // Written by SaveIni; reloaded after a settings save, which also writes panel.ini
        // (held_owned + held_hash). Keeping this copy would drop those keys on the next
        // geometry save.
        IniDocument _ini;
        Dictionary<string, string> _values = new Dictionary<string, string>();
        Dictionary<string, string> _baseline = new Dictionary<string, string>();
        // A preset's keys, written on the next save only: a preset that names only some of a
        // linked row's keys must still write those keys.
        Dictionary<string, string> _presetWrites;
        readonly Dictionary<string, ComboBox> _combos = new Dictionary<string, ComboBox>();
        readonly List<NeonButton> _buttons = new List<NeonButton>();
        readonly Timer _saveTimer = new Timer();
        readonly Timer _poll = new Timer();
        readonly ToolTip _tips = new ToolTip();
        readonly UiFonts _type;
        WheelRouter _wheel;

        SegmentedTabs _tabs;
        TableLayoutPanel _root;
        HeaderStrip _header;
        HeroStrip _hero;
        Panel _contentHost;
        Panel[] _pages = new Panel[0];
        NeonScroll[] _scrolls = new NeonScroll[0];
        TableLayoutPanel _bottom;
        PresetRow _presets;
        PlayRow _playRow;
        LinkStrip _links;
        DetailsPane _details;
        GhostLink _detailsLink;
        FooterStatus _status;

        NeonButton _playButton;
        NeonButton _spotButton;

        string _gameDir;
        string _lastPreset;
        bool _suppress;
        bool _sawGame;
        int _emptyTicks;
        bool _detailsOpen;

        public PanelForm()
        {
            _type = new UiFonts();
            _ini = IniDocument.Read(Config.IniPath);
            _gameDir = Config.FindGameDir(_ini.Get("game_dir"));
            _lastPreset = _ini.Get("last_preset");

            Text = "STARX \u2014 Pre-flight";
            BackColor = Theme.BgDeep;
            ForeColor = Theme.Text;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            Font = _type.Body;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint, true);
            try { Icon = Theme.MakeIcon(); }
            catch (Exception) { /* the window keeps its default icon */ }
            ClientSize = new Size(1000, 740);
            MinimumSize = new Size(920, 720);
            StartPosition = FormStartPosition.CenterScreen;

            Rectangle saved;
            if (Config.TryParseGeometry(_ini.Get("geometry"), out saved) && Config.VisibleOnScreen(saved))
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = saved;
            }

            BuildWindow();
            ThemeTips();

            _saveTimer.Interval = 500;
            _saveTimer.Tick += delegate
            {
                _saveTimer.Stop();
                WriteSettings(true);
            };
            _poll.Interval = 1500;
            _poll.Tick += PollGame;
            FormClosing += OnClosing;

            _wheel = new WheelRouter();
            _wheel.Locate = delegate(Point point)
            {
                foreach (NeonScroll scroll in _scrolls)
                {
                    if (scroll == null || !scroll.Visible) continue;
                    if (scroll.Parent != null && !scroll.Parent.Visible) continue;
                    if (!scroll.IsHandleCreated) continue;
                    if (scroll.RectangleToScreen(scroll.ClientRectangle).Contains(point)) return scroll;
                }
                return null;
            };
            _wheel.MenuOpen = AnyComboOpen;
            Application.AddMessageFilter(_wheel);

            LoadState();
        }

        // -- painting the window itself -----------------------------------------------------
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Rectangle rect = ClientRectangle;
            if (rect.Width <= 0 || rect.Height <= 0) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (LinearGradientBrush brush = new LinearGradientBrush(rect, Theme.BgDeep, Theme.BgLow, 90F))
            {
                ColorBlend blend = new ColorBlend(3);
                blend.Colors = new Color[] { Theme.BgDeep, Theme.BgMid, Theme.BgLow };
                blend.Positions = new float[] { 0F, 0.55F, 1F };
                brush.InterpolationColors = blend;
                g.FillRectangle(brush, rect);
            }

            // One very faint accent bloom in the top-right corner. The client rectangle is
            // the clip, so the ellipse cannot spill onto the frame or a neighbour.
            float radius = 420F;
            PointF center = new PointF(rect.Width - 80F, 30F);
            using (GraphicsPath glowPath = new GraphicsPath())
            {
                glowPath.AddEllipse(center.X - radius, center.Y - radius, radius * 2F, radius * 2F);
                using (PathGradientBrush glow = new PathGradientBrush(glowPath))
                {
                    glow.CenterPoint = center;
                    glow.CenterColor = Color.FromArgb(26, Theme.Accent);
                    glow.SurroundColors = new Color[] { Color.FromArgb(0, Theme.Accent) };
                    Region old = g.Clip;
                    g.SetClip(rect);
                    g.FillPath(glow, glowPath);
                    g.Clip = old;
                }
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyDarkChrome();
        }

        void ApplyDarkChrome()
        {
            if (!IsHandleCreated) return;
            int on = 1;
            TryDwm(20, on);
            TryDwm(35, Theme.ColorRef(Theme.BgDeep));
            TryDwm(36, Theme.ColorRef(Theme.Text));
            TryDwm(34, Theme.ColorRef(Theme.CardBorder));
        }

        void TryDwm(int attribute, int value)
        {
            try
            {
                int payload = value;
                DwmSetWindowAttribute(Handle, attribute, ref payload, sizeof(int));
            }
            catch (Exception)
            {
                // an older build rejects attributes it does not know: the native bar stays
            }
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        // -- building -----------------------------------------------------------------------
        void BuildWindow()
        {
            SuspendLayout();

            TableLayoutPanel root = new TableLayoutPanel();
            _root = root;
            root.Dock = DockStyle.Fill;
            root.BackColor = Color.Transparent;
            root.ColumnCount = 1;
            root.RowCount = 5;
            root.Margin = new Padding(0);
            root.Padding = new Padding(0);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 78F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 152F));
            Controls.Add(root);

            _header = new HeaderStrip();
            _header.Type = _type;
            _header.Dock = DockStyle.Fill;
            _header.Margin = new Padding(0);
            _header.ChangeClicked += delegate { ChooseFolder(); };
            root.Controls.Add(_header, 0, 0);

            _hero = new HeroStrip();
            _hero.Type = _type;
            _hero.Dock = DockStyle.Fill;
            _hero.Margin = new Padding(16, 0, 16, 0);
            root.Controls.Add(_hero, 0, 1);

            _tabs = new SegmentedTabs();
            _tabs.Type = _type;
            _tabs.Margin = new Padding(16, 8, 0, 0);
            _tabs.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            foreach (Tab tab in Config.Tabs) _tabs.AddTitle(tab.Title);
            _tabs.Height = 36;
            _tabs.Width = _tabs.PreferredWidth;
            _tabs.SelectedIndexChanged += delegate { ShowPage(_tabs.SelectedIndex); };
            root.Controls.Add(_tabs, 0, 2);

            _contentHost = new Panel();
            _contentHost.Dock = DockStyle.Fill;
            _contentHost.BackColor = Color.Transparent;
            _contentHost.Margin = new Padding(16, 4, 16, 6);
            root.Controls.Add(_contentHost, 0, 3);

            _bottom = new TableLayoutPanel();
            _bottom.Dock = DockStyle.Fill;
            _bottom.BackColor = Color.Transparent;
            _bottom.ColumnCount = 1;
            _bottom.RowCount = 5;
            _bottom.AutoSize = false;
            _bottom.Margin = new Padding(16, 0, 16, 0);
            _bottom.Padding = new Padding(0, 0, 0, 6);
            _bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));
            _bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 62F));
            _bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 22F));
            _bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 0F));
            _bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 22F));
            root.Controls.Add(_bottom, 0, 4);

            _presets = new PresetRow(_type);
            _presets.Dock = DockStyle.Fill;
            _presets.Margin = new Padding(0);
            foreach (Preset preset in Config.Presets)
            {
                string title = preset.Title;
                _presets.AddChip(title, delegate { ApplyPreset(title); });
            }
            _bottom.Controls.Add(_presets, 0, 0);

            _playRow = new PlayRow(_type);
            _playRow.Dock = DockStyle.Fill;
            _playRow.Margin = new Padding(0);
            _bottom.Controls.Add(_playRow, 0, 1);
            _playButton = _playRow.Play;
            _spotButton = _playRow.Spot;
            _playButton.Click += delegate { Play(false); };
            _spotButton.Click += delegate { Play(true); };
            _tips.SetToolTip(_playButton, "Writes the settings file, swaps in ZX-pending.exe if there is one, then runs ZX.exe play here.");
            _tips.SetToolTip(_spotButton,
                "Runs ZZZ - play.cmd: it mirrors the golden saves over the live ones and restarts at the captured spot.");
            _detailsLink = _playRow.Details;
            _detailsLink.Activate += delegate { ToggleDetails(); };
            _tips.SetToolTip(_detailsLink, "The settings file path and the command Play runs.");

            _links = new LinkStrip();
            _links.Type = _type;
            _links.Tips = _tips;
            _links.Dock = DockStyle.Fill;
            _links.Margin = new Padding(0, 2, 0, 0);
            _links.Add("Reload", delegate { Reload(); }, "Reads the settings file and the game folder again.");
            _links.Add("Open logs", delegate { OpenFolder(Path.Combine(Config.VictoryHome, "logs"), "the logs"); },
                "The layer's logs (%LOCALAPPDATA%\\victory\\logs).");
            _links.Add("Open saves", delegate { OpenFolder(Path.Combine(Config.VictoryHome, "save-golden"), "the golden saves"); },
                "%LOCALAPPDATA%\\victory\\save-golden: what the captured-spot launch mirrors over the live saves.");
            _links.Add("Open game folder", delegate { OpenFolder(_gameDir, "the game folder"); },
                "The folder that holds ZX.exe.");
            _links.Add("Open settings file", delegate { OpenSettings(); }, Config.SettingsPath);
            _bottom.Controls.Add(_links, 0, 2);

            _details = new DetailsPane();
            _details.Type = _type;
            _details.Dock = DockStyle.Fill;
            _details.Margin = new Padding(0, 6, 0, 4);
            _details.Visible = false;
            _bottom.Controls.Add(_details, 0, 3);

            _status = new FooterStatus();
            _status.Type = _type;
            _status.Dock = DockStyle.Fill;
            _status.Margin = new Padding(0);
            _bottom.Controls.Add(_status, 0, 4);

            BuildPages();
            AddButtonSurrounds();

            AcceptButton = _playButton;
            ResumeLayout(true);
        }

        void AddButtonSurrounds()
        {
            _buttons.Clear();
            _buttons.Add(_playButton);
            _buttons.Add(_spotButton);
            foreach (Control control in _presets.Controls)
            {
                NeonButton chip = control as NeonButton;
                if (chip != null) _buttons.Add(chip);
            }
        }

        /// <summary>One page per tab in the layout, in its order; each page scrolls a stack of
        /// section cards, and every card's rows come from that section.</summary>
        void BuildPages()
        {
            _pages = new Panel[Config.Tabs.Length];
            _scrolls = new NeonScroll[Config.Tabs.Length];
            for (int i = 0; i < Config.Tabs.Length; i++)
            {
                Tab tab = Config.Tabs[i];
                Panel page = new Panel();
                page.Dock = DockStyle.Fill;
                page.BackColor = Color.Transparent;
                page.Padding = new Padding(0);
                page.Margin = new Padding(0);
                page.Visible = i == 0;

                NeonScroll scroll = new NeonScroll();
                scroll.Dock = DockStyle.Fill;
                scroll.Margin = new Padding(0);

                StackPanel stack = new StackPanel();
                foreach (Section section in tab.Sections)
                {
                    stack.Controls.Add(new SectionCard(section, _type, MakeCombo));
                }
                scroll.SetContent(stack);

                page.Controls.Add(scroll);
                _contentHost.Controls.Add(page);
                _pages[i] = page;
                _scrolls[i] = scroll;
            }
            if (_pages.Length > 0) ShowPage(0);
        }

        NeonCombo MakeCombo(Row row)
        {
            NeonCombo combo = new NeonCombo();
            combo.Font = _type.Body;
            combo.Tag = row;
            combo.SelectedIndexChanged += ChoiceChanged;
            int width = 250;
            foreach (Choice choice in row.Choices)
            {
                width = Math.Max(width, Theme.Measure(choice.Text, _type.Body) + 34);
            }
            combo.DropDownWidth = width;
            combo.DropDownHeight = Math.Min(420, (row.Choices.Length + 1) * 20 + 8);
            _combos[row.Key] = combo;
            return combo;
        }

        void ShowPage(int index)
        {
            for (int i = 0; i < _pages.Length; i++)
            {
                _pages[i].Visible = i == index;
            }
            if (index >= 0 && index < _scrolls.Length)
            {
                _scrolls[index].Relayout();
                _scrolls[index].Invalidate();
            }
        }

        void ToggleDetails()
        {
            _detailsOpen = !_detailsOpen;
            _details.Visible = _detailsOpen;
            _bottom.RowStyles[3].Height = _detailsOpen ? 130F : 0F;
            if (_root != null) _root.RowStyles[4].Height = _detailsOpen ? 282F : 152F;
            _detailsLink.Expanded = _detailsOpen;
            _detailsLink.Invalidate();
            _bottom.PerformLayout();
            PerformLayout();
            RefreshSurrounds();
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            RefreshSurrounds();
        }

        void RefreshSurrounds()
        {
            if (!IsHandleCreated) return;
            foreach (NeonButton button in _buttons)
            {
                if (button == null || !button.IsHandleCreated) continue;
                Point at = PointToClient(button.PointToScreen(Point.Empty));
                button.SurroundColor = Theme.BackgroundAt(at.Y + button.Height / 2, ClientSize.Height);
                button.Invalidate();
            }
        }

        void ThemeTips()
        {
            _tips.OwnerDraw = true;
            _tips.Popup += delegate(object sender, PopupEventArgs e)
            {
                string text = _tips.GetToolTip(e.AssociatedControl) ?? string.Empty;
                Size size = TextRenderer.MeasureText(text, _type.Note, new Size(420, 1000),
                    TextFormatFlags.WordBreak);
                e.ToolTipSize = new Size(size.Width + 16, size.Height + 12);
            };
            _tips.Draw += delegate(object sender, DrawToolTipEventArgs e)
            {
                using (SolidBrush fill = new SolidBrush(Theme.CardBottom))
                {
                    e.Graphics.FillRectangle(fill, e.Bounds);
                }
                using (Pen edge = new Pen(Theme.CardBorder))
                {
                    e.Graphics.DrawRectangle(edge, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
                }
                Rectangle textRect = new Rectangle(e.Bounds.X + 8, e.Bounds.Y + 6,
                    Math.Max(0, e.Bounds.Width - 16), Math.Max(0, e.Bounds.Height - 12));
                TextRenderer.DrawText(e.Graphics, e.ToolTipText, _type.Note, textRect, Theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
            };
        }

        bool AnyComboOpen()
        {
            foreach (ComboBox combo in _combos.Values)
            {
                if (combo.DroppedDown) return true;
            }
            return false;
        }

        // -- state --------------------------------------------------------------------------
        void LoadState()
        {
            string warning;
            _values = Config.LoadValues(out warning);
            // What the file holds now: only a row that leaves it is written back.
            _baseline = new Dictionary<string, string>(_values);
            _suppress = true;
            foreach (Row row in Config.Rows)
            {
                RefreshCombo(row);
            }
            _suppress = false;

            _gameDir = Config.FindGameDir(_ini.Get("game_dir"));
            _lastPreset = _ini.Get("last_preset");
            _presets.SetSelected(_lastPreset);
            UpdateFolderLabel();
            UpdateDetails();

            if (Config.LayoutError != null)
            {
                Status(FirstLines(Config.LayoutError, 3), true);
            }
            else if (warning != null)
            {
                Status(warning, true);
            }
            else if (!string.IsNullOrEmpty(_lastPreset))
            {
                Status("Ready \u00B7 settings go to " + Config.SettingsFolderLabel +
                    " \u00B7 last preset: " + _lastPreset);
            }
            else
            {
                Status("Ready \u00B7 settings go to " + Config.SettingsFolderLabel);
            }
        }

        // -- the combo's list is the row's own: rebuilt on every load/reload, so the
        // declared choices are always all there and a stale "keep what F1 saved" entry
        // cannot pile up. The current token is selected; if the file holds something the
        // row does not offer, it is added once at the end, worded by ShownFor.
        void RefreshCombo(Row row)
        {
            ComboBox combo;
            if (!_combos.TryGetValue(row.Key, out combo)) return;
            string token = _values[row.Key];
            combo.BeginUpdate();
            try
            {
                combo.Items.Clear();
                int index = -1;
                foreach (Choice choice in row.Choices)
                {
                    int at = combo.Items.Add(choice);
                    if (choice.Value == token) index = at;
                }
                if (index < 0)
                {
                    index = combo.Items.Add(new Choice(token, Config.ShownFor(row, token)));
                }
                combo.SelectedIndex = index;
            }
            finally
            {
                combo.EndUpdate();
            }
        }

        void ChoiceChanged(object sender, EventArgs e)
        {
            if (_suppress) return;
            ComboBox combo = sender as ComboBox;
            if (combo == null) return;
            Row row = combo.Tag as Row;
            Choice choice = combo.SelectedItem as Choice;
            if (row == null || choice == null) return;
            _values[row.Key] = choice.Value;
            UpdateDetails();
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        void UpdateFolderLabel()
        {
            bool ok = !string.IsNullOrEmpty(_gameDir) && File.Exists(Path.Combine(_gameDir, Config.ExeName));
            _header.Folder = ok ? _gameDir : "No game folder \u2014 choose the folder with " + Config.ExeName;
            _header.FolderOk = ok;
            _header.Invalidate();
        }

        void UpdateDetails()
        {
            if (_details == null) return;
            StringBuilder sb = new StringBuilder();
            sb.Append("settings  ").Append(Theme.ForHumans(Config.SettingsPath)).Append("\r\n");
            bool ok = !string.IsNullOrEmpty(_gameDir) && File.Exists(Path.Combine(_gameDir, Config.ExeName));
            if (ok)
            {
                sb.Append("\r\nplay      \"").Append(Path.Combine(_gameDir, Config.ExeName)).Append("\" play\r\n");
                sb.Append("\r\nspot      cd /d \"").Append(_gameDir).Append("\"  &&  cmd /c \"").Append(Config.SpotCmd).Append("\"");
            }
            else
            {
                sb.Append("\r\nplay      choose the game folder first");
            }
            _details.Body = sb.ToString();
            _details.Invalidate();
        }

        void Status(string text, bool error)
        {
            if (_status == null) return;
            _status.Set(text, error);
        }

        void Status(string text)
        {
            Status(text, false);
        }

        /// <summary>The first few lines of a multi-line layout warning, joined so the one
        /// status line names each problem instead of showing a wall of text.</summary>
        internal static string FirstLines(string text, int lines)
        {
            if (string.IsNullOrEmpty(text)) return text;
            List<string> kept = new List<string>();
            int total = 0;
            foreach (string raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                total++;
                if (kept.Count < lines) kept.Add(line);
            }
            string joined = string.Join("  \u2022  ", kept.ToArray());
            if (total > kept.Count) joined += "  \u2022  \u2026";
            if (joined.Length > 400) joined = joined.Substring(0, 397) + "\u2026";
            return joined;
        }

        // -- writing ------------------------------------------------------------------------
        bool WriteSettings(bool loud)
        {
            bool wrote;
            string error;
            if (!Config.TryWriteSettings(_values, _baseline, _gameDir, out wrote, out error, _presetWrites))
            {
                Status("Could not write " + Config.SettingsPath + ": " + error, true);
                return false;
            }
            // One-shot: the preset's keys are not re-written by every later save (the timer,
            // the close, Play). A failed write above keeps them for the retry.
            _presetWrites = null;
            // From here the file is the new truth: changing a row back is a change again.
            if (wrote)
            {
                _baseline = new Dictionary<string, string>(_values);
                // A settings save also wrote panel.ini (held_owned + held_hash). Re-read it,
                // or the next SaveIni would write this window's older copy and drop those keys.
                _ini = IniDocument.Read(Config.IniPath);
            }
            UpdateDetails();
            if (loud)
            {
                string missing = MissingPromptAtlas();
                if (missing != null) Status(missing, true);
                else if (wrote) Status("Settings written to " + Config.SettingsPath + ".");
                else Status("Nothing to write: no row differs from " + Config.SettingsPath + ".");
            }
            return true;
        }

        string MissingPromptAtlas()
        {
            Row row = Config.RowOfKind("streams");
            if (row == null) return null;
            string token;
            if (!_values.TryGetValue(row.Key, out token)) return null;
            string atlas = Config.StreamsAtlasFor(token);
            if (atlas == null) return null;
            string path = Path.Combine(Config.VictoryHome, atlas);
            if (File.Exists(path)) return null;
            return atlas + " is not in " + Config.VictoryHome + ": the prompts will not be replaced this run.";
        }

        void ApplyPreset(string title)
        {
            Preset preset = Config.FindPreset(title);
            if (preset == null) return;
            // A linked row's choice comes from the keys the preset sets; LinkedToken only
            // matches a choice whose every key the preset names, so a partial preset leaves
            // the row's selection alone and its keys are written individually below.
            foreach (Row row in Config.Rows)
            {
                if (!row.IsLinked) continue;
                string matched = Config.LinkedToken(row, preset.Values);
                if (matched != null) _values[row.Key] = matched;
            }
            // Every ordinary row the preset names takes its value; anything else is not this
            // panel's to write.
            foreach (KeyValuePair<string, string> pair in preset.Values)
            {
                Row row = Config.FindRow(pair.Key);
                if (row == null || row.IsLinked) continue;
                _values[pair.Key] = pair.Value;
            }
            // The preset's keys are written one by one on the next save, so a preset that
            // names only some of a linked row's keys still writes the keys it names.
            _presetWrites = new Dictionary<string, string>(preset.Values,
                StringComparer.OrdinalIgnoreCase);
            _lastPreset = title;
            _ini.Set("last_preset", title);
            SaveIni();
            _saveTimer.Stop();
            if (WriteSettings(false))
            {
                // The file is the new truth: every visible selection is re-derived from it,
                // so a partial preset shows the combination it actually produced.
                RederiveFromFile();
                _presets.SetSelected(title);
                Status(title + " preset applied; settings written to " + Config.SettingsPath + ". Tweak any row after it.");
            }
        }

        /// <summary>Re-reads the settings file and rebuilds every combo's selection from it.</summary>
        void RederiveFromFile()
        {
            string warning;
            _values = Config.LoadValues(out warning);
            _baseline = new Dictionary<string, string>(_values);
            _suppress = true;
            foreach (Row row in Config.Rows) RefreshCombo(row);
            _suppress = false;
            UpdateDetails();
            if (warning != null) Status(warning, true);
        }

        void SaveIni()
        {
            try
            {
                Rectangle bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                _ini.Set("geometry", bounds.Width + "x" + bounds.Height + "+" + bounds.X + "+" + bounds.Y);
                if (!string.IsNullOrEmpty(_gameDir)) _ini.Set("game_dir", _gameDir);
                _ini.Save(Config.IniPath);
            }
            catch (Exception)
            {
                // the window's own state is never worth a message
            }
        }

        // -- actions ------------------------------------------------------------------------
        void ChooseFolder()
        {
            try
            {
                using (FolderBrowserDialog dialog = new FolderBrowserDialog())
                {
                    dialog.Description = "Where is the game (the folder with " + Config.ExeName + ")?";
                    dialog.ShowNewFolderButton = false;
                    if (!string.IsNullOrEmpty(_gameDir) && Directory.Exists(_gameDir))
                        dialog.SelectedPath = _gameDir;
                    else if (Directory.Exists(Config.DefaultGameDir))
                        dialog.SelectedPath = Config.DefaultGameDir;
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    string chosen = dialog.SelectedPath;
                    if (!File.Exists(Path.Combine(chosen, Config.ExeName)))
                    {
                        Status("No " + Config.ExeName + " in " + chosen + " - pick the folder that holds it.", true);
                        return;
                    }
                    _gameDir = chosen;
                    _ini.Set("game_dir", chosen);
                    SaveIni();
                    UpdateFolderLabel();
                    UpdateDetails();
                    Status("Game folder: " + chosen);
                }
            }
            catch (Exception error)
            {
                Status("Could not choose the folder: " + error.Message, true);
            }
        }

        void Reload()
        {
            string warning;
            Dictionary<string, string> values = Config.LoadValues(out warning);
            _values = values;
            _baseline = new Dictionary<string, string>(values);
            _suppress = true;
            foreach (Row row in Config.Rows) RefreshCombo(row);
            _suppress = false;
            _gameDir = Config.FindGameDir(_ini.Get("game_dir"));
            UpdateFolderLabel();
            UpdateDetails();
            Status(warning != null ? warning : "Reloaded " + Config.SettingsPath + ".", warning != null);
        }

        void OpenFolder(string path, string what)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
            {
                Status(what + " is not there: " + (path ?? "(no folder)"), true);
                return;
            }
            try
            {
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            }
            catch (Exception error)
            {
                Status("Could not open " + what + ": " + error.Message, true);
            }
        }

        void OpenSettings()
        {
            if (!WriteSettings(false)) return;
            try
            {
                Process.Start(new ProcessStartInfo { FileName = Config.SettingsPath, UseShellExecute = true });
                Status("Opened " + Config.SettingsPath + ".");
            }
            catch (Exception error)
            {
                Status("Could not open the settings file: " + error.Message, true);
            }
        }

        void Play(bool fromSpot)
        {
            try
            {
                PlayChecked(fromSpot);
            }
            catch (Exception error)
            {
                Status("Could not start: " + error.Message, true);
            }
        }

        void PlayChecked(bool fromSpot)
        {
            if (string.IsNullOrEmpty(_gameDir) || !File.Exists(Path.Combine(_gameDir, Config.ExeName)))
            {
                Status(Config.ExeName + " is not in a game folder - choose the game folder first.", true);
                ChooseFolder();
                if (string.IsNullOrEmpty(_gameDir) || !File.Exists(Path.Combine(_gameDir, Config.ExeName))) return;
            }

            // A run already up holds its image and its GPU memory: ask before ending it.
            // Only this folder's ZX.exe counts: another folder's run (or a measurement of
            // its own) is not the panel's to end.
            Process[] running = Config.GameProcessesIn(_gameDir);
            if (running.Length > 0)
            {
                DialogResult answer = MessageBox.Show(this,
                    "A run of " + Config.ExeName + " in " + _gameDir + " is already up - kill it and start again?",
                    "StarX", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                foreach (Process p in running)
                {
                    int pid = p.Id;
                    if (answer == DialogResult.Yes)
                    {
                        try
                        {
                            p.Kill(); // exactly the pid whose image is in this folder, and nothing else
                        }
                        catch (Exception error)
                        {
                            Status("Could not end pid " + pid + ": " + error.Message, true);
                        }
                    }
                    p.Dispose();
                }
                if (answer != DialogResult.Yes)
                {
                    Status("Left the running game alone.");
                    return;
                }
                if (!Config.WaitForNoGame(6, _gameDir))
                {
                    Status("The running game did not end - not starting another.", true);
                    return;
                }
            }

            if (!fromSpot)
            {
                try
                {
                    SwapPending();
                }
                catch (Exception error)
                {
                    Status("Could not swap " + Config.PendingName + " in: " + error.Message, true);
                    return;
                }
            }

            if (!WriteSettings(false)) return;

            ProcessStartInfo start = new ProcessStartInfo();
            start.WorkingDirectory = _gameDir;
            start.UseShellExecute = true;
            if (fromSpot)
            {
                if (!File.Exists(Path.Combine(_gameDir, Config.SpotCmd)))
                {
                    Status(Config.SpotCmd + " is not in the game folder.", true);
                    return;
                }
                start.FileName = "cmd.exe";
                start.Arguments = "/c \"" + Config.SpotCmd + "\"";
            }
            else
            {
                start.FileName = Path.Combine(_gameDir, Config.ExeName);
                start.Arguments = "play";
            }
            Process process = Process.Start(start);
            if (process == null)
            {
                Status("Windows did not start " + start.FileName + ".", true);
                return;
            }
            int started = process.Id;
            process.Dispose();

            _sawGame = false;
            _emptyTicks = 0;
            _playButton.Enabled = false;
            _spotButton.Enabled = false;
            _poll.Start();
            Status("Running (" + (fromSpot ? "the captured spot" : "play") + "), pid " + started +
                   ". This window stays open; Play is disabled until the game exits.");
        }

        /// <summary>A file that starts with the DOS header's `MZ`: a staged build, not an empty
        /// or half-copied one (swapping one of those in leaves no ZX.exe at all).</summary>
        static bool LooksLikeProgram(string path)
        {
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (stream.Length < 2) return false;
                return stream.ReadByte() == 'M' && stream.ReadByte() == 'Z';
            }
        }

        void SwapPending()
        {
            string pending = Path.Combine(_gameDir, Config.PendingName);
            if (!File.Exists(pending)) return;
            if (!LooksLikeProgram(pending))
            {
                throw new IOException(Config.PendingName + " is empty or is not a program (no MZ header): " +
                                      "it was left alone and " + Config.ExeName + " still runs.");
            }
            string exe = Path.Combine(_gameDir, Config.ExeName);
            string backup = exe + ".bak";
            Exception last = null;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                try
                {
                    if (File.Exists(exe))
                    {
                        // The build that is replaced stays as ZX.exe.bak: a bad staged swap can
                        // be undone, where a null backup left nothing to go back to.
                        if (File.Exists(backup)) File.Delete(backup);
                        File.Replace(pending, exe, backup);
                    }
                    else
                    {
                        File.Move(pending, exe);
                    }
                    Status(Config.PendingName + " was swapped in as " + Config.ExeName + ".");
                    return;
                }
                catch (IOException error)
                {
                    last = error;
                }
                catch (UnauthorizedAccessException error)
                {
                    last = error;
                }
                System.Threading.Thread.Sleep(250);
            }
            throw (last ?? new IOException("the file stayed locked"));
        }

        void PollGame(object sender, EventArgs e)
        {
            Process[] running = Config.GameProcessesIn(_gameDir);
            if (running.Length > 0)
            {
                foreach (Process p in running) p.Dispose();
                _sawGame = true;
                _emptyTicks = 0;
                return;
            }
            _emptyTicks++;
            int needed = _sawGame ? 2 : 5;
            if (_emptyTicks < needed) return;
            _poll.Stop();
            _playButton.Enabled = true;
            _spotButton.Enabled = true;
            Status(_sawGame ? "The game exited. Play is enabled again." : "The game exited, or did not start. Play is enabled again.");
        }

        void OnClosing(object sender, FormClosingEventArgs e)
        {
            _saveTimer.Stop();
            _poll.Stop();
            SaveIni();
            bool wrote;
            string error;
            if (!Config.TryWriteSettings(_values, _baseline, _gameDir, out wrote, out error, _presetWrites))
            {
                MessageBox.Show(this, "Could not write " + Config.SettingsPath + ":\r\n" + error,
                    "StarX panel", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // -- keyboard -----------------------------------------------------------------------
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape && !AnyComboOpen())
            {
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_wheel != null) Application.RemoveMessageFilter(_wheel);
                _tips.Dispose();
                _saveTimer.Dispose();
                _poll.Dispose();
                _type.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
