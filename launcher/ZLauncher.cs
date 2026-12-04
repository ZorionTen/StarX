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

        static string ResolveVictoryHome()
        {
            // The layer itself honours VICTORY_HOME (play.rs, home()); the panel follows it, so a
            // test folder can hold both sides' files without touching the real ones.
            string named = Environment.GetEnvironmentVariable("VICTORY_HOME");
            if (!string.IsNullOrEmpty(named)) return named;
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, "victory");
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
    // The theme: black, white and blue; the controls that paint their own edges.
    // --------------------------------------------------------------------------------------
    static class Theme
    {
        public static readonly Color Window = Color.FromArgb(0x07, 0x09, 0x0C);
        public static readonly Color Panel = Color.FromArgb(0x0C, 0x10, 0x16);
        public static readonly Color Input = Color.FromArgb(0x0A, 0x0E, 0x13);
        public static readonly Color Text = Color.FromArgb(0xE6, 0xEE, 0xF7);
        public static readonly Color Muted = Color.FromArgb(0x7F, 0x93, 0xA8);
        public static readonly Color Accent = Color.FromArgb(0x22, 0xB8, 0xFF);
        public static readonly Color Glow = Color.FromArgb(0x0E, 0x4A, 0x6B);
        public static readonly Color GlowFar = Color.FromArgb(0x0A, 0x2C, 0x40);
        public static readonly Color Selection = Color.FromArgb(0x12, 0x28, 0x3A);
        public static readonly Color Pressed = Color.FromArgb(0x0A, 0x1A, 0x26);
        public static readonly Color DisabledText = Color.FromArgb(0x41, 0x52, 0x5F);
        public static readonly Color DimBorder = Color.FromArgb(0x1A, 0x3A, 0x50);
        public static readonly Color Preview = Color.FromArgb(0x05, 0x07, 0x0A);
        public static readonly Color PreviewText = Color.FromArgb(0x9F, 0xD8, 0xFF);
        public static readonly Color ErrorBack = Color.FromArgb(0x0A, 0x2A, 0x3A);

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

        /// <summary>A 32x32 icon drawn in memory: a blue X, no file beside the exe.</summary>
        public static Icon MakeIcon()
        {
            using (Bitmap bitmap = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (SolidBrush glow = new SolidBrush(Color.FromArgb(70, Accent)))
                    {
                        g.FillEllipse(glow, 3, 3, 26, 26);
                    }
                    using (Pen pen = new Pen(Accent, 3F))
                    {
                        pen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                        pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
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

    /// <summary>A panel with a 1px neon edge and, when asked, a two-ring glow just outside
    /// it. Only the painting changes: it still hosts children like any Panel.</summary>
    sealed class NeonPanel : Panel
    {
        public string Caption;
        public Color BorderColor = Theme.Accent;
        public Color CaptionColor = Theme.Accent;
        public bool Glow;
        public Font CaptionFont;

        public NeonPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            int inset = Glow ? 2 : 0;
            if (Glow)
            {
                using (Pen far = new Pen(Theme.GlowFar))
                {
                    e.Graphics.DrawRectangle(far, 0, 0, Width - 1, Height - 1);
                }
                using (Pen glow = new Pen(Theme.Glow))
                {
                    e.Graphics.DrawRectangle(glow, 1, 1, Width - 3, Height - 3);
                }
            }
            if (Width > inset * 2 && Height > inset * 2)
            {
                using (Pen border = new Pen(BorderColor))
                {
                    e.Graphics.DrawRectangle(border, inset, inset,
                        Width - 1 - inset * 2, Height - 1 - inset * 2);
                }
            }
            if (!string.IsNullOrEmpty(Caption))
            {
                Font font = CaptionFont ?? Font;
                TextRenderer.DrawText(e.Graphics, Theme.Tracked(Caption), font,
                    new Rectangle(Padding.Left, 4, Math.Max(0, Width - Padding.Horizontal), font.Height + 2),
                    CaptionColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
    }

    /// <summary>A flat button that paints its own fill, 1px blue edge and centred text:
    /// fill lightens on hover, darkens when pressed, and the edge brightens on focus.</summary>
    sealed class NeonButton : Button
    {
        bool _hover;
        bool _pressed;

        public NeonButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 1;
            FlatAppearance.BorderColor = Theme.Accent;
            FlatAppearance.MouseOverBackColor = Theme.Selection;
            FlatAppearance.MouseDownBackColor = Theme.Pressed;
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            DoubleBuffered = true;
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
            Color fill = !Enabled ? Theme.Panel : (_pressed ? Theme.Pressed : (_hover ? Theme.Selection : Theme.Panel));
            using (SolidBrush background = new SolidBrush(fill))
            {
                e.Graphics.FillRectangle(background, ClientRectangle);
            }
            Color edge = !Enabled ? Theme.DimBorder : ((Focused || _hover) ? Theme.Accent : Theme.DimBorder);
            using (Pen border = new Pen(edge))
            {
                e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle,
                Enabled ? Theme.Text : Theme.DisabledText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    /// <summary>A DropDownList that paints its own closed box (fill, 1px edge, text,
    /// arrow) and owner-draws every item, so neither the box nor the list is system-white.</summary>
    sealed class NeonCombo : ComboBox
    {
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
            using (SolidBrush background = new SolidBrush(Theme.Input))
            {
                e.Graphics.FillRectangle(background, ClientRectangle);
            }
            Color edge = Focused && Enabled ? Theme.Accent : Theme.DimBorder;
            using (Pen border = new Pen(edge))
            {
                e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            }
            string text = SelectedIndex >= 0 ? GetItemText(Items[SelectedIndex]) : string.Empty;
            Rectangle textRect = new Rectangle(5, 1, Math.Max(0, Width - 26), Math.Max(0, Height - 2));
            TextRenderer.DrawText(e.Graphics, text, Font, textRect,
                Enabled ? Theme.Text : Theme.DisabledText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            int x = Width - 13;
            int y = Height / 2 - 1;
            using (Pen arrow = new Pen(Enabled ? Theme.Accent : Theme.DisabledText))
            {
                e.Graphics.DrawLine(arrow, x - 4, y - 2, x, y + 2);
                e.Graphics.DrawLine(arrow, x, y + 2, x + 4, y - 2);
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
            Rectangle textRect = new Rectangle(e.Bounds.X + 5, e.Bounds.Y,
                Math.Max(0, e.Bounds.Width - 10), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, textRect,
                Enabled ? Theme.Text : Theme.DisabledText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            // Keyboard users need to see which row Enter takes. Items only (never the closed
            // box), and only while the combo has focus: a blurred list must not look active.
            if (Focused && (e.State & DrawItemState.Focus) == DrawItemState.Focus)
            {
                ControlPaint.DrawFocusRectangle(e.Graphics, textRect, Theme.Text, fill);
            }
        }
    }

    /// <summary>The tabs: one header per tab, painted here so neither the strip nor the
    /// headers are the system's white. A header is muted on the window colour; the selected
    /// one is the brighter text on the input colour with a 2px accent underline.</summary>
    sealed class NeonTabControl : TabControl
    {
        const int WM_PAINT = 0x000F;
        const int WM_ERASEBKGND = 0x0014;
        const int WM_PRINTCLIENT = 0x0318;

        public NeonTabControl()
        {
            // TabControl is a native control: forcing UserPaint on it faults inside
            // comctl32 when a header is clicked, so the theme is laid over the native
            // pass in WndProc instead. These styles are for the flicker only, and the
            // framework is free to ignore them.
            try
            {
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            }
            catch (Exception)
            {
                // an old framework that refuses the style: the window still works
            }
            DrawMode = TabDrawMode.OwnerDrawFixed;
            SizeMode = TabSizeMode.Fixed;
            ItemSize = new Size(120, 30);
            Padding = new Point(0, 0);
            BackColor = Theme.Window;
            ForeColor = Theme.Text;
        }

        /// <summary>Widths the headers to their own titles (and DPI), so none is cut off.</summary>
        public void FitToTitles()
        {
            int width = 0;
            foreach (TabPage page in TabPages)
            {
                Size size = TextRenderer.MeasureText(page.Text, Font);
                width = Math.Max(width, size.Width);
            }
            ItemSize = new Size(width + 34, Math.Max(26, Font.Height + 12));
        }

        void DrawHeader(Graphics g, int index, Rectangle rect)
        {
            bool selected = SelectedIndex == index;
            using (SolidBrush fill = new SolidBrush(selected ? Theme.Input : Theme.Window))
            {
                g.FillRectangle(fill, rect);
            }
            Rectangle textRect = new Rectangle(rect.X, rect.Y, rect.Width, Math.Max(0, rect.Height - 2));
            string title = index >= 0 && index < TabPages.Count ? TabPages[index].Text : string.Empty;
            TextRenderer.DrawText(g, title, Font, textRect,
                selected ? Theme.Text : Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            if (selected)
            {
                using (SolidBrush underline = new SolidBrush(Theme.Accent))
                {
                    g.FillRectangle(underline, rect.X, rect.Bottom - 2, rect.Width, 2);
                }
            }
        }

        /// <summary>The strip and its headers, over whatever the native control drew.</summary>
        void PaintTabs(Graphics g)
        {
            if (TabCount == 0)
            {
                // No layout loaded: an empty page area, still on the window colour.
                using (SolidBrush empty = new SolidBrush(Theme.Window))
                {
                    g.FillRectangle(empty, 0, 0, Width, Height);
                }
                return;
            }
            int strip = DisplayRectangle.Top;
            if (strip <= 0) strip = ItemSize.Height + 6;
            using (SolidBrush back = new SolidBrush(Theme.Window))
            {
                g.FillRectangle(back, 0, 0, Width, strip);
            }
            for (int i = 0; i < TabCount; i++)
            {
                DrawHeader(g, i, GetTabRect(i));
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_ERASEBKGND)
            {
                // PaintTabs covers the whole strip: erasing first would only flash it white.
                m.Result = (IntPtr)1;
                return;
            }
            base.WndProc(ref m);
            try
            {
                if (m.Msg == WM_PAINT)
                {
                    using (Graphics g = Graphics.FromHwnd(Handle))
                    {
                        PaintTabs(g);
                    }
                }
                else if (m.Msg == WM_PRINTCLIENT && m.WParam != IntPtr.Zero)
                {
                    using (Graphics g = Graphics.FromHdc(m.WParam))
                    {
                        PaintTabs(g);
                    }
                }
            }
            catch (Exception)
            {
                // a paint that cannot happen is not worth ending the window for
            }
        }

        // The native pass asks for each header before the overpaint: filling it here too
        // keeps the system colour from showing for the instant before PaintTabs runs.
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            DrawHeader(e.Graphics, e.Index, e.Bounds);
        }

        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            base.OnSelectedIndexChanged(e);
            // A page that has never been shown was never given the display size, so its
            // docked stack is still zero pixels wide: lay it out now that it is on screen.
            TabPage page = SelectedTab;
            if (page != null)
            {
                page.PerformLayout();
                foreach (Control child in page.Controls)
                {
                    child.PerformLayout();
                }
                page.Invalidate(true);
            }
            Invalidate();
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
        readonly List<Label> _notes = new List<Label>();
        readonly Timer _saveTimer = new Timer();
        readonly Timer _poll = new Timer();
        readonly ToolTip _tips = new ToolTip();
        readonly Font _headingFont;
        readonly Font _noteFont;
        readonly Font _hintFont;
        readonly Font _captionFont;

        NeonTabControl _tabs;
        Label _status;
        Label _folderLabel;
        TextBox _preview;
        Button _playButton;
        Button _spotButton;

        string _gameDir;
        string _lastPreset;
        bool _suppress;
        bool _sawGame;
        int _emptyTicks;

        public PanelForm()
        {
            _ini = IniDocument.Read(Config.IniPath);
            _gameDir = Config.FindGameDir(_ini.Get("game_dir"));
            _lastPreset = _ini.Get("last_preset");

            Text = "StarX \u2014 before you play";
            BackColor = Theme.Window;
            ForeColor = Theme.Text;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            Font = SystemFonts.MessageBoxFont ?? SystemFonts.DefaultFont;
            _headingFont = new Font(Font.FontFamily, Font.Size + 2F, FontStyle.Bold);
            _noteFont = new Font(Font.FontFamily, Math.Max(7F, Font.Size - 0.75F));
            _hintFont = new Font(_noteFont, FontStyle.Italic);
            _captionFont = new Font(Font.FontFamily, 8.25F, FontStyle.Bold);
            try { Icon = Theme.MakeIcon(); }
            catch (Exception) { /* the window keeps its default icon */ }
            ClientSize = new Size(800, 700);
            MinimumSize = new Size(720, 620);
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

            LoadState();
        }

        // -- building -----------------------------------------------------------------------
        void BuildWindow()
        {
            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.BackColor = Theme.Window;
            root.ColumnCount = 1;
            root.RowCount = 3;
            root.Padding = new Padding(8, 6, 8, 6);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);

            root.Controls.Add(BuildTop(), 0, 0);

            _tabs = new NeonTabControl();
            _tabs.Dock = DockStyle.Fill;
            _tabs.Margin = new Padding(0, 6, 0, 6);
            root.Controls.Add(_tabs, 0, 1);
            BuildTabs();

            root.Controls.Add(BuildBottom(), 0, 2);

            FixWrap();
        }

        Control BuildTop()
        {
            TableLayoutPanel top = new TableLayoutPanel();
            top.AutoSize = true;
            top.Dock = DockStyle.Top;
            top.BackColor = Theme.Window;
            top.ColumnCount = 2;
            top.RowCount = 2;
            top.Margin = new Padding(0);
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label heading = new Label();
            heading.Text = "Settings for the next run";
            heading.AutoSize = true;
            heading.BackColor = Theme.Window;
            heading.ForeColor = Theme.Text;
            heading.Font = _headingFont;
            heading.Margin = new Padding(0, 0, 8, 2);
            top.Controls.Add(heading, 0, 0);
            top.SetColumnSpan(heading, 2);

            _folderLabel = new Label();
            _folderLabel.AutoSize = true;
            _folderLabel.BackColor = Theme.Window;
            _folderLabel.ForeColor = Theme.Text;
            _folderLabel.MaximumSize = new Size(600, 0);
            _folderLabel.Margin = new Padding(0, 6, 8, 0);
            top.Controls.Add(_folderLabel, 0, 1);

            Button choose = new NeonButton();
            choose.Text = "Choose...";
            choose.AutoSize = true;
            choose.Anchor = AnchorStyles.Right;
            choose.Margin = new Padding(0, 3, 0, 0);
            choose.Click += delegate { ChooseFolder(); };
            _tips.SetToolTip(choose, "The folder that holds ZX.exe.");
            top.Controls.Add(choose, 1, 1);

            return top;
        }

        /// <summary>One page per tab in the layout, in its order; each page scrolls a stack of
        /// section cards, and every card's rows come from that section.</summary>
        void BuildTabs()
        {
            foreach (Tab tab in Config.Tabs)
            {
                TabPage page = new TabPage(tab.Title);
                page.BackColor = Theme.Window;
                page.UseVisualStyleBackColor = false;
                page.Padding = new Padding(0);
                page.Margin = new Padding(0);

                Panel scroll = new Panel();
                scroll.Dock = DockStyle.Fill;
                scroll.BackColor = Theme.Window;
                scroll.AutoScroll = true;
                scroll.Padding = new Padding(5, 6, 5, 0);
                scroll.SizeChanged += delegate { FixWrap(); };

                TableLayoutPanel groups = new TableLayoutPanel();
                groups.Dock = DockStyle.Top;
                groups.AutoSize = true;
                groups.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                groups.BackColor = Theme.Window;
                groups.ColumnCount = 1;
                groups.RowCount = Math.Max(1, tab.Sections.Length);
                groups.Margin = new Padding(0);
                groups.Padding = new Padding(0);
                groups.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

                foreach (Section section in tab.Sections)
                {
                    groups.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    groups.Controls.Add(BuildSection(section), 0, groups.Controls.Count);
                }

                scroll.Controls.Add(groups);
                page.Controls.Add(scroll);
                _tabs.TabPages.Add(page);
            }
            _tabs.FitToTitles();
        }

        Control BuildSection(Section section)
        {
            NeonPanel box = new NeonPanel();
            box.Caption = section.Title;
            box.CaptionFont = _captionFont;
            box.Glow = true;
            box.AutoSize = true;
            box.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            box.Dock = DockStyle.Top;
            box.Padding = new Padding(11, 23, 11, 9);
            box.Margin = new Padding(0, 0, 0, 8);

            TableLayoutPanel table = new TableLayoutPanel();
            table.Dock = DockStyle.Top;
            table.AutoSize = true;
            table.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            table.BackColor = Theme.Panel;
            table.ColumnCount = 2;
            table.Padding = new Padding(0);
            table.Margin = new Padding(0);
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 250));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            int row = 0;
            if (!string.IsNullOrEmpty(section.Hint))
            {
                Label hint = MakeNote(section.Hint, true);
                table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                table.Controls.Add(hint, 0, row);
                table.SetColumnSpan(hint, 2);
                row++;
            }
            foreach (Row setting in section.Rows)
            {
                Label label = new Label();
                label.Text = setting.Label;
                label.AutoSize = true;
                label.BackColor = Theme.Panel;
                label.ForeColor = Theme.Text;
                label.Anchor = AnchorStyles.Left;
                label.Margin = new Padding(0, 7, 10, 2);

                ComboBox combo = new NeonCombo();
                combo.DropDownStyle = ComboBoxStyle.DropDownList;
                combo.Width = 250;
                combo.Anchor = AnchorStyles.Left;
                combo.Margin = new Padding(0, 4, 0, 2);
                combo.Tag = setting;
                combo.SelectedIndexChanged += ChoiceChanged;
                _combos[setting.Key] = combo;

                Label note = MakeNote(setting.Note, false);

                table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                table.Controls.Add(label, 0, row);
                table.Controls.Add(combo, 1, row);
                table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                table.Controls.Add(note, 0, row + 1);
                table.SetColumnSpan(note, 2);
                row += 2;
            }
            table.RowCount = Math.Max(1, row);

            box.Controls.Add(table);
            return box;
        }

        Label MakeNote(string text, bool hint)
        {
            Label note = new Label();
            note.Text = text;
            note.AutoSize = true;
            note.BackColor = Theme.Panel;
            note.ForeColor = Theme.Muted;
            note.Font = hint ? _hintFont : _noteFont;
            note.MaximumSize = new Size(640, 0);
            note.Margin = new Padding(0, 0, 0, 6);
            _notes.Add(note);
            return note;
        }

        Control BuildBottom()
        {
            TableLayoutPanel bottom = new TableLayoutPanel();
            bottom.AutoSize = true;
            bottom.Dock = DockStyle.Top;
            bottom.BackColor = Theme.Window;
            bottom.ColumnCount = 1;
            bottom.RowCount = 5;
            bottom.Margin = new Padding(0);
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // presets
            bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // Play
            bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // the tool buttons
            bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 92)); // the preview
            bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // the status line

            // Presets come from the layout, in its order: one button per entry, no more.
            FlowLayoutPanel presets = new FlowLayoutPanel();
            presets.AutoSize = true;
            presets.WrapContents = false;
            presets.BackColor = Theme.Window;
            presets.Margin = new Padding(0, 0, 0, 4);
            Label presetsLabel = new Label();
            presetsLabel.Text = "Start from";
            presetsLabel.AutoSize = true;
            presetsLabel.BackColor = Theme.Window;
            presetsLabel.ForeColor = Theme.Muted;
            presetsLabel.Margin = new Padding(0, 5, 6, 0);
            presets.Controls.Add(presetsLabel);
            foreach (Preset preset in Config.Presets)
            {
                Button button = new NeonButton();
                button.Text = preset.Title;
                button.AutoSize = true;
                button.Margin = new Padding(2, 2, 0, 0);
                string title = preset.Title;
                button.Click += delegate { ApplyPreset(title); };
                presets.Controls.Add(button);
            }
            bottom.Controls.Add(presets, 0, 0);

            FlowLayoutPanel playRow = new FlowLayoutPanel();
            playRow.AutoSize = true;
            playRow.WrapContents = false;
            playRow.BackColor = Theme.Window;
            playRow.Margin = new Padding(0, 0, 0, 4);

            _playButton = new NeonButton();
            _playButton.Text = "Play";
            _playButton.Size = new Size(96, 30);
            _playButton.Margin = new Padding(0, 0, 6, 0);
            _playButton.Click += delegate { Play(false); };
            _tips.SetToolTip(_playButton, "Writes the settings file, swaps in ZX-pending.exe if there is one, then runs ZX.exe play here.");
            playRow.Controls.Add(_playButton);

            _spotButton = new NeonButton();
            _spotButton.Text = "Play from the captured spot";
            _spotButton.AutoSize = true;
            _spotButton.Height = 30;
            _spotButton.Margin = new Padding(0, 0, 0, 0);
            _spotButton.Click += delegate { Play(true); };
            _tips.SetToolTip(_spotButton,
                "Runs ZZZ - play.cmd: it mirrors the golden saves over the live ones and restarts at the captured spot.");
            playRow.Controls.Add(_spotButton);

            bottom.Controls.Add(playRow, 0, 1);

            FlowLayoutPanel tools = new FlowLayoutPanel();
            tools.AutoSize = true;
            tools.WrapContents = false;
            tools.BackColor = Theme.Window;
            tools.Margin = new Padding(0, 0, 0, 4);

            AddTool(tools, "Reload", delegate { Reload(); }, "Reads the settings file and the game folder again.");
            AddTool(tools, "Open logs", delegate { OpenFolder(Path.Combine(Config.VictoryHome, "logs"), "the logs"); },
                "The layer's logs (%LOCALAPPDATA%\\victory\\logs).");
            AddTool(tools, "Open saves", delegate { OpenFolder(Path.Combine(Config.VictoryHome, "save-golden"), "the golden saves"); },
                "%LOCALAPPDATA%\\victory\\save-golden: what the captured-spot launch mirrors over the live saves.");
            AddTool(tools, "Open game folder", delegate { OpenFolder(_gameDir, "the game folder"); },
                "The folder that holds ZX.exe.");
            AddTool(tools, "Open settings file", delegate { OpenSettings(); },
                Config.SettingsPath);

            bottom.Controls.Add(tools, 0, 2);

            NeonPanel previewFrame = new NeonPanel();
            previewFrame.Glow = false;
            previewFrame.BorderColor = Theme.DimBorder;
            previewFrame.BackColor = Theme.Preview;
            previewFrame.Padding = new Padding(1);
            previewFrame.Dock = DockStyle.Fill;
            previewFrame.Margin = new Padding(0, 2, 0, 4);

            _preview = new TextBox();
            _preview.Multiline = true;
            _preview.ReadOnly = true;
            _preview.WordWrap = false;
            _preview.ScrollBars = ScrollBars.Both;
            _preview.Dock = DockStyle.Fill;
            _preview.Font = new Font("Consolas", 8.25F);
            _preview.BackColor = Theme.Preview;
            _preview.ForeColor = Theme.PreviewText;
            _preview.BorderStyle = BorderStyle.None;
            _preview.Margin = new Padding(0);
            previewFrame.Controls.Add(_preview);
            bottom.Controls.Add(previewFrame, 0, 3);

            _status = new Label();
            _status.AutoSize = false;
            _status.Dock = DockStyle.Fill;
            _status.Height = 18;
            _status.BackColor = Theme.Window;
            _status.ForeColor = Theme.PreviewText;
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _status.AutoEllipsis = true;
            _status.Margin = new Padding(0, 0, 0, 0);
            bottom.Controls.Add(_status, 0, 4);

            return bottom;
        }

        void AddTool(FlowLayoutPanel row, string text, EventHandler click, string tip)
        {
            Button button = new NeonButton();
            button.Text = text;
            button.AutoSize = true;
            button.Margin = new Padding(0, 0, 4, 0);
            button.Click += click;
            _tips.SetToolTip(button, tip);
            row.Controls.Add(button);
        }

        void ThemeTips()
        {
            _tips.OwnerDraw = true;
            _tips.Popup += delegate(object sender, PopupEventArgs e)
            {
                string text = _tips.GetToolTip(e.AssociatedControl) ?? string.Empty;
                Size size = TextRenderer.MeasureText(text, Font, new Size(420, 1000),
                    TextFormatFlags.WordBreak);
                e.ToolTipSize = new Size(size.Width + 16, size.Height + 12);
            };
            _tips.Draw += delegate(object sender, DrawToolTipEventArgs e)
            {
                using (SolidBrush fill = new SolidBrush(Theme.Panel))
                {
                    e.Graphics.FillRectangle(fill, e.Bounds);
                }
                using (Pen edge = new Pen(Theme.DimBorder))
                {
                    e.Graphics.DrawRectangle(edge, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
                }
                Rectangle textRect = new Rectangle(e.Bounds.X + 8, e.Bounds.Y + 6,
                    Math.Max(0, e.Bounds.Width - 16), Math.Max(0, e.Bounds.Height - 12));
                TextRenderer.DrawText(e.Graphics, e.ToolTipText, Font, textRect, Theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
            };
        }

        void FixWrap()
        {
            int width = ClientSize.Width;
            if (width <= 0) width = 800;
            int wrap = Math.Max(320, width - 110);
            foreach (Label note in _notes)
            {
                if (note.MaximumSize.Width != wrap) note.MaximumSize = new Size(wrap, 0);
            }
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
            UpdateFolderLabel();
            UpdatePreview();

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
                Status("Ready. Last preset: " + _lastPreset + ".");
            }
            else
            {
                Status("Ready. Settings go to " + Config.SettingsPath + ".");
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
            UpdatePreview();
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        void UpdateFolderLabel()
        {
            bool ok = !string.IsNullOrEmpty(_gameDir) && File.Exists(Path.Combine(_gameDir, Config.ExeName));
            if (ok)
            {
                _folderLabel.Text = "Game folder: " + _gameDir;
                _folderLabel.ForeColor = Theme.Text;
            }
            else
            {
                _folderLabel.Text = "No game folder with " + Config.ExeName + " - choose it.";
                _folderLabel.ForeColor = Theme.Accent;
            }
        }

        void UpdatePreview()
        {
            if (_preview == null) return;
            _preview.Text = Config.PreviewText(_gameDir, _values);
        }

        void Status(string text, bool error)
        {
            if (_status == null) return;
            _status.Text = text;
            _status.ForeColor = error ? Theme.Text : Theme.PreviewText;
            _status.BackColor = error ? Theme.ErrorBack : Theme.Window;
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
            UpdatePreview();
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
                    UpdatePreview();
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
            UpdatePreview();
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
    }
}
