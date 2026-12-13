using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using KSP.Localization;
using KSP.UI.Screens;

namespace LauncherRating
{
    /// <summary>Saving the vessel in the editor into Ships/VAB/rocket of the current save the way the stock «Save» button
    /// does (the craft, its thumbnail; the load window then lists it): the name and description go into the editor's
    /// fields, the stock save folder is pointed at «rocket» for the save, and the stock save itself runs
    /// (EditorLogic.onSaveConfirm, private: the name, the undo point of the last save, the backup, the thumbnail).
    /// The folder the player saves to is given back after it. Not saved — the editor's name and description are given back
    /// too; saved but a later step failed — saved, with a warning.</summary>
    static class Saver
    {
        public const string FolderName = "rocket";

        static readonly MethodInfo SetDefaultSaveFolder = typeof(EditorDriver).GetMethod("SetDefaultSaveFolder",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, null, new[] { typeof(string) }, null);
        static readonly MethodInfo GetSaveData = typeof(CraftProfileInfo).GetMethod("GetSaveData",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, null, new[] { typeof(string), typeof(string) }, null);
        static readonly MethodInfo OnSaveConfirm = typeof(EditorLogic).GetMethod("onSaveConfirm",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, Type.EmptyTypes, null);
        static bool loadmetaWarned;

        /// <summary>The editor's marks of its last save (onSaveConfirm sets them before it writes the file): the undo point of the
        /// «unsaved changes» question when leaving, and the name the overwrite question compares with. Given back when the craft
        /// is not written; the name one cleared after a save (the stock Save into the player's folder then asks before it
        /// overwrites a craft of the same name there).</summary>
        static readonly FieldInfo[] SaveMarks = new[] { "undoIndexAtLastSave", "vesselNameAtLastSave", "vesselNameAtLastSave_Sanitized" }
            .Select(n => typeof(EditorLogic).GetField(n, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)).ToArray();
        static readonly FieldInfo LastSavedName = SaveMarks[2];

        static string L(string key, params object[] args) => Localizer.Format("#LauncherRating_" + key, args);

        /// <summary>saves/&lt;save&gt;/Ships/VAB/rocket (SPH in the hangar).</summary>
        public static string Folder() => Path.Combine(KSPUtil.ApplicationRootPath, "saves", HighLogic.SaveFolder, "Ships",
            ShipConstruction.GetShipsSubfolderFor(EditorDriver.editorFacility), FolderName);

        /// <summary>The names of the crafts in the folder, without «.craft»; none when there is no folder.</summary>
        public static List<string> Existing()
        {
            string dir = Folder();
            return Directory.Exists(dir) ? Directory.GetFiles(dir, "*.craft").Select(Path.GetFileNameWithoutExtension).ToList() : new List<string>();
        }

        public sealed class Result
        {
            public string Path;
            /// <summary>The craft is saved, but something after it failed (in the game's language); null — all went well.</summary>
            public string Warning;
        }

        /// <summary>Saves the editor's vessel under <paramref name="name"/> with <paramref name="description"/>. Throws (the
        /// real cause, in the game's language where it is ours) when the craft is not on disk after it; the editor's name and
        /// description are as before then.</summary>
        public static Result Save(string name, string description)
        {
            var editor = EditorLogic.fetch ?? throw new InvalidOperationException("no editor");
            string dir = Folder();
            Directory.CreateDirectory(dir);
            string oldName = editor.shipNameField.text, oldDescription = editor.shipDescriptionField.text;
            string oldShipName = editor.ship.shipName, oldShipDescription = editor.ship.shipDescription;
            var oldMarks = SaveMarks.Select(f => f?.GetValue(editor)).ToArray();
            editor.shipNameField.text = name;
            editor.shipDescriptionField.text = description;
            // the stock saves under the field's text (it cuts a long name): the file is that one
            string path = Path.Combine(dir, KSPUtil.SanitizeString(editor.shipNameField.text, '_', true) + ".craft");
            var result = new Result { Path = path };
            try
            {
                if (SetDefaultSaveFolder != null && OnSaveConfirm != null)
                    StockSave(editor, dir, result);
                else
                {
                    // The stock members are gone (another game version): the same steps by hand, without the undo point.
                    Log.Warning("EditorLogic.onSaveConfirm or EditorDriver.SetDefaultSaveFolder not found: saving without them");
                    editor.ship.shipName = editor.shipNameField.text;
                    editor.ship.shipDescription = description;
                    ShipConstruction.CreateBackup(editor.ship);
                    ShipConstruction.SaveShipToPath(editor.shipNameField.text, dir);
                }
                if (!File.Exists(path)) throw new IOException(L("ErrNoFile", path));
            }
            catch (Exception e)
            {
                var cause = Unwrap(e);
                if (File.Exists(path))
                {
                    // written (the thumbnail or the folder after it failed): saved, the player is told what did not go
                    Log.Warning($"saved {path}, but: {cause}");
                    result.Warning = result.Warning == null ? cause.Message : cause.Message + "; " + result.Warning;
                }
                else
                {
                    editor.shipNameField.text = oldName;
                    editor.shipDescriptionField.text = oldDescription;
                    editor.ship.shipName = oldShipName;
                    editor.ship.shipDescription = oldShipDescription;
                    // the editor would think the vessel saved: no question about unsaved changes when leaving
                    for (int i = 0; i < SaveMarks.Length; i++)
                        if (SaveMarks[i] != null) SaveMarks[i].SetValue(editor, oldMarks[i]);
                    if (SaveMarks.Any(f => f == null)) Log.Warning("EditorLogic's marks of the last save not all found: the editor may think the vessel saved");
                    if (cause == e) throw;
                    throw new IOException(cause.Message, cause);
                }
            }
            // the save folder is the player's again, the last saved name the launcher's: cleared, so the stock Save of this name
            // into the player's folder asks before overwriting a craft there
            if (LastSavedName != null && LastSavedName.FieldType == typeof(string)) LastSavedName.SetValue(editor, "");
            WriteLoadmeta(path);
            return result;
        }

        /// <summary>The stock save into <paramref name="dir"/>; the player's folder given back after it, its failure only
        /// warned (the craft is saved by then).</summary>
        static void StockSave(EditorLogic editor, string dir, Result result)
        {
            string before = EditorDriver.DefaultCraftSavePath;
            if (!(SetDefaultSaveFolder.Invoke(null, new object[] { dir }) is bool ok) || !ok)
                throw new IOException(L("ErrFolder", dir));
            try
            {
                OnSaveConfirm.Invoke(editor, null);
            }
            finally
            {
                if (string.IsNullOrEmpty(before) || before == dir)
                    Log.Warning($"the stock save folder was «{before}»: left at {dir}");
                else
                    try
                    {
                        if (!(SetDefaultSaveFolder.Invoke(null, new object[] { before }) is bool back) || !back)
                        {
                            Log.Warning($"the stock save folder {before} not given back (the game refused it): the stock Save button saves into {dir} now");
                            result.Warning = L("WarnFolder", dir);
                        }
                    }
                    catch (Exception e)
                    {
                        Log.Warning($"the stock save folder {before} not given back: {Unwrap(e)}");
                        result.Warning = L("WarnFolder", dir);
                    }
            }
        }

        /// <summary>The load window's record of the craft (parts, stages), as it writes it itself when it first lists the file
        /// (it does then anyway: a failure here is only logged).</summary>
        internal static void WriteLoadmeta(string path)
        {
            if (GetSaveData == null)
            {
                if (!loadmetaWarned) Log.Warning("CraftProfileInfo.GetSaveData not found: no .loadmeta written (the load window writes it itself)");
                loadmetaWarned = true;
                return;
            }
            try
            {
                GetSaveData.Invoke(null, new object[] { path, Path.ChangeExtension(path, ".loadmeta") });
            }
            catch (Exception e)
            {
                Log.Warning($"no .loadmeta for {path} (the load window writes it itself): {Unwrap(e)}");
            }
        }

        /// <summary>The exception a reflected call threw, not its wrapper.</summary>
        public static Exception Unwrap(Exception e)
        {
            while (e is TargetInvocationException t && t.InnerException != null) e = t.InnerException;
            return e;
        }
    }
}
