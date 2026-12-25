using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Homestead.Bases;
using Homestead.Colonies;
using Homestead.Construction;
using Homestead.Finance;
using Homestead.Help.Core;
using Homestead.Passengers.Core;
using Homestead.Roads;
using Homestead.UI;
using Homestead.Yard;
using KSP.Localization;
using KSP.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Homestead.Help
{
    /// <summary>
    /// The help (todo/homestead-help-tz.md; roadmap item 28): on the left the list of pages, on the right the open one. Opened by the «?» of any window of the mod (HsWindow, Core/HelpPlaces)
    /// on the page about it, by the button «Справка» of a part (<see cref="Homestead_Help"/>) and by «С чего начать» of the start window and of the finances' settings.
    /// The pages are text files: GameData/Homestead/Help/{ru,en-us} and, after them, GameData/*/HomesteadHelp/{ru,en-us} of the others (the pack); read at the first opening of a game session.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class HelpWindow : MonoBehaviour
    {
        const string PagePref = "page";
        /// <summary>How often the guide looks for steps done while it is open, s.</summary>
        const float LookSeconds = 2f;
        const int BackMax = 50;

        static HelpWindow instance;
        static HelpBook book;
        /// <summary>The folder of each part's pictures, as GameDatabase names it.</summary>
        static readonly Dictionary<string, string> Pictures = new Dictionary<string, string>();
        /// <summary>What was said in KSP.log once already.</summary>
        static readonly HashSet<string> Said = new HashSet<string>();

        HsWindow window;
        RectTransform page;
        readonly Dictionary<string, HelpRow> rows = new Dictionary<string, HelpRow>();
        readonly List<string> back = new List<string>();
        /// <summary>Steps of the guide the player opened (true) or closed (false) by a click; the others — the first not done is open.</summary>
        readonly Dictionary<string, bool> opened = new Dictionary<string, bool>();
        string current;
        float lookedAt;
        /// <summary>Frames until the list is scrolled to the open page: a window just shown is laid out only after some (HsRefit).</summary>
        int showRow;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Help_" + key, args);
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        static void Once(string what)
        {
            if (Said.Add(what)) Debug.LogWarning("[Homestead] help: " + what);
        }

        void Awake() => instance = this;

        void OnDestroy()
        {
            window?.Destroy();
            window = null;
            if (instance == this) instance = null;
        }

        void Update()
        {
            if (window == null || !window.Visible || current != HelpPlaces.Start || Time.realtimeSinceStartup - lookedAt < LookSeconds) return;
            lookedAt = Time.realtimeSinceStartup;
            if (HelpScenario.Instance != null && HelpScenario.Instance.Look(false)) Try(() => Draw(false));
        }

        void LateUpdate()
        {
            if (showRow <= 0 || --showRow > 0 || window == null || !window.Visible) return;
            if (current != null && rows.TryGetValue(current, out var row)) window.ShowInSide((RectTransform)row.transform);
        }

        // ------------------------------------------------------------------ opening

        /// <summary>The «?» of a window: the first of <paramref name="pages"/> there is; that page is open already — close the help.</summary>
        public static void Toggle(string[] pages, HsWindow from)
        {
            if (instance == null)
            {
                Once("asked for in a scene without its keeper");
                return;
            }
            string name = Book.First(pages);
            if (name == null)
            {
                Once($"no page {string.Join("|", pages ?? new string[0])} for the window «{from?.Id}» — the guide is opened");
                name = HelpPlaces.Start;
            }
            if (instance.window != null && instance.window.Visible && instance.current == name) instance.window.Close();
            else instance.Open(name, from);
        }

        /// <summary>Open the help on a page («part/page»); null — the one it was left on.</summary>
        public static void Show(string name) => instance?.Open(name, null);

        static HelpBook Book
        {
            get
            {
                if (book != null) return book;
                string data = Path.Combine(KSPUtil.ApplicationRootPath, "GameData");
                var parts = new List<HelpPart> { new HelpPart { Name = HelpBook.Own, Folder = Path.Combine(data, "Homestead", "Help") } };
                Pictures[HelpBook.Own] = "Homestead/Help/pics/";
                foreach (string dir in Directory.GetDirectories(data).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).Where(d => Directory.Exists(Path.Combine(d, "HomesteadHelp"))))
                {
                    string name = Path.GetFileName(dir);
                    parts.Add(new HelpPart { Name = name, Folder = Path.Combine(dir, "HomesteadHelp") });
                    Pictures[name] = name + "/HomesteadHelp/pics/";
                }
                book = HelpBook.Read(parts, Ru ? "ru" : HelpBook.English, Once);
                Debug.Log($"[Homestead] help: {book.Names.Count()} pages of {string.Join(", ", parts.Select(p => p.Name).ToArray())}");
                return book;
            }
        }

        /// <summary>What a click or the timer asks: when it fails, the player is told and the window goes — made anew at the next opening, never left with half a page.</summary>
        void Try(Action what)
        {
            try
            {
                what();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] help window failed on the page {current}: {e}");
                ScreenMessages.PostScreenMessage(L("Failed"), 8f, ScreenMessageStyle.UPPER_CENTER);
                window?.Destroy();
                window = null;
                rows.Clear();
                back.Clear();
                current = null;
            }
        }

        void Open(string name, HsWindow from)
        {
            if (HsCanvas.Get() == null) return;   // a moment after a scene change: the next click
            if (HelpScenario.Instance == null && HighLogic.CurrentGame?.Mode == Game.Modes.CAREER) Once("the scenario of the guide is not loaded in this career — no marks at its steps");
            Try(() =>
            {
                name = name ?? HsPrefs.GetText(HelpPlaces.HelpWindow, PagePref);
                if (Book.Page(name) == null)
                {
                    if (!string.IsNullOrEmpty(name)) Once($"no page «{name}» — the guide is opened");
                    name = HelpPlaces.Start;
                }
                if (Book.Page(name) == null) name = Book.Names.FirstOrDefault() ?? throw new FileNotFoundException("no pages in GameData/Homestead/Help");
                if (window == null) Build();
                bool was = window.Visible;
                Go(name, was);
                window.Visible = true;
                window.Raise();
                if (!was) Beside(from);
                window.FitHeight();
            });
        }

        /// <summary>Just opened over the window it was asked from: moved beside it, to the right or to the left, where there is room — the two are read together.</summary>
        void Beside(HsWindow from)
        {
            if (from == null) return;
            float width = HsStyle.HelpWidth, screen = Screen.width / HsCanvas.Get().Scale;
            float x = window.Root.anchoredPosition.x, left = from.Root.anchoredPosition.x, right = left + from.Root.rect.width;
            if (x >= right || x + width <= left) return;
            if (right + HsStyle.Step + width <= screen) x = right + HsStyle.Step;
            else if (left - HsStyle.Step - width >= 0) x = left - HsStyle.Step - width;
            else return;
            window.Root.anchoredPosition = new Vector2(x, from.Root.anchoredPosition.y);
        }

        void Build()
        {
            rows.Clear();
            current = null;
            window = new HsWindow(HelpPlaces.HelpWindow, L("Title"), GameDatabase.Instance.GetTexture("Homestead/Icons/House", false), HsStyle.HelpWidth, false, HsStyle.HelpList);
            foreach (var s in Book.Sections.Where(s => s.Pages.Count > 0))
            {
                if (rows.Count > 0) HsUi.Gap(window.Side, HsStyle.Step * 2);
                HsUi.Text(window.Side, s.Title, HsStyle.SizeLabel, HsStyle.Lichen);
                foreach (string name in s.Pages) rows[name] = HelpRow.Create(window.Side, Book.Page(name).Title, () => Try(() => Go(name, true)));
            }
        }

        // ------------------------------------------------------------------ the page

        /// <summary>To a page; <paramref name="keep"/> — «Назад» comes back to the one shown now.</summary>
        void Go(string name, bool keep)
        {
            if (keep && current != null && current != name)
            {
                back.Add(current);
                if (back.Count > BackMax) back.RemoveAt(0);
            }
            if (!keep) back.Clear();
            Turn(name);
        }

        void Turn(string name)
        {
            if (current != name) opened.Clear();
            current = name;
            HsPrefs.SetText(HelpPlaces.HelpWindow, PagePref, name);
            foreach (var r in rows) r.Value.Select(r.Key == name);
            if (name == HelpPlaces.Start)
            {
                lookedAt = Time.realtimeSinceStartup;
                HelpScenario.Instance?.Look(true);
            }
            Draw(true);
            showRow = HsRefit.Again + 1;
        }

        void Draw(bool fromTop)
        {
            if (page != null)
            {
                page.gameObject.SetActive(false);   // destroyed only at the end of the frame: not to be laid out with the new one
                Destroy(page.gameObject);
            }
            HsTooltip.Instance?.Hide();
            var p = Book.Page(current);
            var v = HsUi.Vertical(window.Body, "page", HsStyle.Step);
            HsUi.Layout(v, -1, -1, 1);
            page = (RectTransform)v.transform;

            var head = HsUi.Horizontal(page, "head", HsStyle.ColGap);
            head.childAlignment = TextAnchor.UpperLeft;
            HsUi.Layout(head, -1, -1, 1);
            HsUi.Text(head.transform, p.Title, HsStyle.SizeMain, HsStyle.Birch, true);
            var b = HsButton.Create(head.transform, L("Back"), Back);
            b.SetEnabled(back.Count > 0, L("BackNone"));

            Blocks(page, p.Blocks, HsStyle.Birch);
            if (p.Steps.Count > 0) Steps(p);
            page.gameObject.SetLayerRecursive(5, 0);
            if (fromTop) window.ScrollTo(1);
            window.FitHeight();
        }

        void Back()
        {
            if (back.Count == 0) return;
            string name = back[back.Count - 1];
            back.RemoveAt(back.Count - 1);
            Turn(name);
        }

        void Blocks(Transform to, List<HelpBlock> all, Color color)
        {
            var blocks = HelpText.Shown(all, name => TextureOf(name) != null);
            for (int i = 0; i < blocks.Count; i++)
            {
                var b = blocks[i];
                switch (b.Kind)
                {
                    case HelpKind.Head:
                        Linked(HsUi.Text(to, Fill(b.Text), HsStyle.SizeHeader, color, true), b.Text);
                        break;
                    case HelpKind.Gap:
                        HsUi.Gap(to, i + 1 < blocks.Count && blocks[i + 1].Kind == HelpKind.Head ? HsStyle.Step * 2 : HsStyle.Step);
                        break;
                    case HelpKind.Picture:
                        Picture(to, b.Text);
                        break;
                    default:
                        Linked(HsUi.Text(to, b.Kind == HelpKind.Item ? "•<indent=" + UI.Core.TextLayout.StepEm + "em>" + Fill(b.Text) + "</indent>" : Fill(b.Text), HsStyle.SizeTable, color), b.Text);
                        break;
                }
            }
        }

        /// <summary>The links of a line work by a click.</summary>
        void Linked(TextMeshProUGUI shown, string written)
        {
            if (!HelpText.Links(written).Any()) return;
            shown.raycastTarget = true;
            shown.gameObject.AddComponent<HelpLinks>().Click = name => Try(() => Go(name, true));
        }

        string Fill(string text) => HelpText.Fill(text,
            n =>
            {
                string v = HelpNumbers.Text(current, n, Sources, Ru);
                if (v == null) Once($"page {current}: no number «{n}» — «?» is shown");
                return v;
            },
            (id, words) =>
            {
                string name = Book.Find(HelpBook.PartOf(current), id);
                if (name == null) Once($"page {current}: no page «{id}» to go to — plain words are shown");
                return name == null ? null : $"<link=\"{name}\"><color=#{ColorUtility.ToHtmlStringRGB(HsStyle.Wheat)}><u>{words}</u></color></link>";
            });

        static HelpSources Sources => new HelpSources
        {
            Finance = Finances.Model, BaseScan = BasesOptions.ScanThreshold * 100,
            SurveyHours = PartLoader.getPartInfoByName("SurfaceScanner")?.partPrefab?.FindModuleImplementing<Homestead_SurveyModule>()?.surveyHours,
            CampT = CampSites.Rules?.CapT, SlabDays = CampSites.Rules?.Slab?.CureDays, LineKW = LineKits.Rules?.CapacityKW,
            NeedsFirst = Settlements.Model?.Levels.FirstOrDefault()?.UpTo, SettlementKm = Settlements.Model?.LinkM / 1000,
            YardT = YardCraft.PerModuleT > 0 ? YardCraft.PerModuleT : (double?)null, RoadKm = RoadSites.Rules?.PieceKm, GuestRest = GuestRules.RestDays,
        };

        Texture2D TextureOf(string name) => Pictures.TryGetValue(HelpBook.PartOf(current), out string folder) ? GameDatabase.Instance.GetTexture(folder + name, false) : null;

        /// <summary>A picture as wide as the text, twice smaller than its file (made for the scale of 2).</summary>
        void Picture(Transform to, string name)
        {
            var texture = TextureOf(name);
            var rt = HsUi.Node(to, "picture");
            rt.gameObject.AddComponent<CanvasRenderer>();
            var image = rt.gameObject.AddComponent<RawImage>();
            image.texture = texture;
            image.raycastTarget = false;
            float width = Mathf.Min(HsStyle.HelpText, texture.width / 2f);
            HsUi.Layout(image, width, width * texture.height / texture.width);
        }

        // ------------------------------------------------------------------ the guide

        void Steps(HelpPage p)
        {
            var done = HelpScenario.Instance;   // null — no career: the page without marks
            HsUi.Gap(page, HsStyle.Step);
            if (done != null) HsUi.Text(page, L("Done", p.Steps.Count(s => done.IsDone(s.Id)), p.Steps.Count), HsStyle.SizeHeader, HsStyle.Birch, true);
            string first = p.Steps.FirstOrDefault(s => done == null || !done.IsDone(s.Id))?.Id;
            foreach (var step in p.Steps)
            {
                bool isDone = done != null && done.IsDone(step.Id), next = step.Id == first;
                bool open = opened.TryGetValue(step.Id, out bool said) ? said : next;
                var row = HelpRow.Create(page, step.Title, () => Try(() => Press(step.Id, !open)), HsStyle.SizeHeader, done == null ? (bool?)null : isDone);
                row.Paint(isDone ? HsStyle.Lichen : next ? HsStyle.Wheat : HsStyle.Birch);
                if (!open) continue;
                var box = HsUi.Vertical(page, "step_" + step.Id, HsStyle.Step, new RectOffset(done == null ? 0 : (int)HsStyle.ToggleBox + HsStyle.Step * 2, 0, 0, HsStyle.Step * 2));
                HsUi.Layout(box, -1, -1, 1);
                Blocks(box.transform, step.Blocks, isDone ? HsStyle.Lichen : HsStyle.Birch);
                foreach (string id in step.Pages)
                {
                    string name = Book.Find(HelpBook.PartOf(current), id);
                    if (name == null)
                    {
                        Once($"page {current}: no page «{id}» of step «{step.Id}»");
                        continue;
                    }
                    var line = HsUi.Horizontal(box.transform, "more");
                    HsButton.Create(line.transform, L("More", Book.Page(name).Title), () => Go(name, true));
                }
            }
        }

        void Press(string step, bool open)
        {
            opened[step] = open;
            Draw(false);
        }

        // ------------------------------------------------------------------ MCP

        /// <summary>Test (MCP): open a page («» — the last one) and say what is shown.</summary>
        public static string McpShow(string name)
        {
            if (instance == null) return "no help window in this scene";
            instance.Open(string.IsNullOrEmpty(name) ? null : name, null);
            return McpState();
        }

        /// <summary>Test (MCP): the page shown now with its texts, or the list of all pages when closed.</summary>
        public static string McpState()
        {
            var w = instance;
            if (w == null) return "no help window in this scene";
            if (w.window == null || !w.window.Visible) return "closed; pages: " + string.Join(", ", Book.Names.ToArray());
            var sb = new StringBuilder();
            var at = w.window.Root;
            sb.Append(w.current).Append($" at {at.anchoredPosition.x:F0},{at.anchoredPosition.y:F0}, {at.rect.width:F0}x{at.rect.height:F0}, page {w.page.rect.width:F0}x{w.page.rect.height:F0}, back {w.back.Count}\n");
            foreach (var t in w.page.GetComponentsInChildren<TextMeshProUGUI>()) sb.Append(t.text).Append('\n');
            return sb.ToString();
        }

        /// <summary>Test (MCP): «back», «close», «go» — a page of the list or of a link, «step» — a step's row, «scroll» — 1 the top, 0 the end, «link» — the first link of the page.</summary>
        public static string McpPress(string what, string arg)
        {
            var w = instance;
            if (w?.window == null || !w.window.Visible) return "closed";
            switch (what)
            {
                case "back":
                    w.Back();
                    break;
                case "close":
                    w.window.Close();
                    break;
                case "go":
                    if (Book.Page(arg) == null) return "no page " + arg;
                    w.Go(arg, true);
                    break;
                case "scroll":
                    w.window.ScrollTo(float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture));
                    break;
                case "step":
                    w.page.GetComponentsInChildren<HelpRow>().FirstOrDefault(r => r.Text.StartsWith(arg, StringComparison.Ordinal))?.Click();
                    break;
                case "link":
                    var links = w.page.GetComponentInChildren<HelpLinks>();
                    if (links == null) return "no links";
                    links.Click(links.GetComponent<TMP_Text>().textInfo.linkInfo[0].GetLinkID());
                    break;
                default:
                    return "no such press";
            }
            return McpState();
        }

        /// <summary>Test (MCP): the pages of every window and tab open to: the place, the page found.</summary>
        public static string McpPlaces() => string.Join("\n", HelpPlaces.Places.Select(p =>
            p + ": " + (Book.First(HelpPlaces.Of(p.Split('/')[0], p.Contains("/") ? p.Split('/')[1] : null)) ?? "-")).ToArray());
    }

    /// <summary>A line a click opens: a page of the list, a step of the guide (with a square before it, ticked when done). Lighter under the pointer.</summary>
    public class HelpRow : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
    {
        public Action Click;
        Image back, bar;
        TextMeshProUGUI text;
        static Texture2D tick;

        public string Text => text.text;

        /// <param name="ticked">null — no square.</param>
        public static HelpRow Create(Transform parent, string words, Action click, float size = HsStyle.SizeTable, bool? ticked = null)
        {
            var group = HsUi.Horizontal(parent, "line", HsStyle.Step * 2, new RectOffset(0, HsStyle.Step, 0, 0));
            group.gameObject.AddComponent<CanvasRenderer>();
            HsUi.Layout(group, -1, -1, 1, ticked == null ? -1 : HsStyle.RowHeight);   // the list — line under line: all the pages are seen at once at a scale of 1,5 on a screen of 1440
            var row = group.gameObject.AddComponent<HelpRow>();
            row.Click = click;
            row.back = group.gameObject.AddComponent<Image>();
            row.back.color = Color.clear;
            if (ticked == null)
            {
                row.bar = HsUi.Box(group.transform, "bar", Color.clear, HsStyle.TabUnderline, HsStyle.SizeHeader);
            }
            else if (ticked.Value)
            {
                var rt = HsUi.Node(group.transform, "tick");
                rt.gameObject.AddComponent<CanvasRenderer>();
                var image = rt.gameObject.AddComponent<RawImage>();
                image.texture = tick != null ? tick : tick = HsCloseButton.Stroke("HomesteadTick", 5, 17, 12.5f, 9, 12.5f, 9, 27, 25);
                image.color = HsStyle.Lichen;
                image.raycastTarget = false;
                HsUi.Layout(image, HsStyle.ToggleBox, HsStyle.ToggleBox);
            }
            else
            {
                var frame = HsUi.Box(group.transform, "box", HsStyle.Lichen, HsStyle.ToggleBox, HsStyle.ToggleBox);
                var inner = HsUi.Node(frame.transform, "field");
                inner.anchorMin = Vector2.zero;
                inner.anchorMax = Vector2.one;
                inner.offsetMin = new Vector2(HsStyle.ToggleFrame, HsStyle.ToggleFrame);
                inner.offsetMax = -inner.offsetMin;
                inner.gameObject.AddComponent<CanvasRenderer>();
                var field = inner.gameObject.AddComponent<Image>();
                field.color = HsStyle.Spruce;
                field.raycastTarget = false;
            }
            row.text = HsUi.Text(group.transform, words, size, HsStyle.Birch);
            return row;
        }

        public void Select(bool on)
        {
            bar.color = on ? HsStyle.Wheat : Color.clear;
            Paint(on ? HsStyle.Wheat : HsStyle.Birch);
        }

        public void Paint(Color c) => text.color = c;

        public void OnPointerEnter(PointerEventData e) => back.color = HsStyle.Spruce;

        public void OnPointerExit(PointerEventData e) => back.color = Color.clear;

        void OnDisable()
        {
            if (back != null) back.color = Color.clear;
        }

        public void OnPointerClick(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Left) Click?.Invoke();
        }
    }

    /// <summary>The links of a text: a click on one gives its page.</summary>
    public class HelpLinks : MonoBehaviour, IPointerClickHandler
    {
        public Action<string> Click;

        public void OnPointerClick(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left) return;
            var text = GetComponent<TMP_Text>();
            int i = TMP_TextUtilities.FindIntersectingLink(text, e.position, UIMasterController.Instance.uiCamera);
            if (i >= 0) Click?.Invoke(text.textInfo.linkInfo[i].GetLinkID());
        }
    }
}
