// Nonand2Ui.cs - the screen additions of Nonand2DialogKeys.
//
//   * Key settings tab. The game's settings screen already contains a third tab for hot keys
//     (button, list and key-cap row template) that the developers left switched off. This
//     switches it on and fills it with the keys of this plugin (changeable: click a row,
//     press the new key) and the game's own fixed keys (shown for reference).
//   * Level information. The game has no "recommended level", so this shows what it does
//     have: the level of every enemy in battle and before a battle, a guide level worked
//     out from the enemies (see tools/gen_leveldata.py), and the numbers behind the
//     recommended attributes of dispatch requests.
//
// Unlike the key part (Nonand2DialogKeys.cs, reflection only) this file uses the game's
// generated interop types directly, so it needs a modern C# compiler (see build.ps1).
// Every hook is optional: one that does not fit the game version is skipped, and one that
// fails three times switches itself off. Nothing here changes game data or saves.
using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Script.View.Setting;
using UnityEngine;
using UnityEngine.UI;
using L10nText = Script.Components.L10nText;
using UObject = UnityEngine.Object;

namespace Nonand2DialogKeys
{
    // Gives the plugin one call per frame that does not depend on any game screen.
    public class N2Driver : MonoBehaviour
    {
        public N2Driver(IntPtr ptr) : base(ptr) { }
        public void Update() { Ui.Poll(); }
    }

    internal static partial class Ui
    {
        static ManualLogSource _log;
        static ConfigEntry<bool> _cfgKeyTab, _cfgHudLv, _cfgAllyLv, _cfgFormation, _cfgEvent, _cfgExplore, _cfgDispatch, _cfgResultNames;
        static ConfigEntry<string> _cfgKeyTabLabel;
        static readonly Dictionary<string, int> _errors = new Dictionary<string, int>();
        static Font _font;

        // created on use: touching this class must not call into the game
        static Color Gold { get { return new Color(1f, 0.84f, 0.42f, 1f); } }
        static Color Good { get { return new Color(0.55f, 0.95f, 0.55f, 1f); } }
        const string GoldHex = "#FFD66B";

        internal static bool KeyTabOn { get { return _keyTabHooked; } }
        internal static string KeyTabName { get { return TabLabel().Length > 0 ? TabLabel() : "3\u3064\u76EE\u306E\u30BF\u30D6"; } }
        static bool _keyTabHooked;

        // ------------------------------------------------------------------ setup

        internal static void Install(BasePlugin plugin, Harmony harmony, ConfigFile cfg, ManualLogSource log)
        {
            _log = log;
            _cfgKeyTab = cfg.Bind("Settings", "KeyTab", true,
                "Adds a key settings tab to the game's settings screen (the game's own, unused third tab).");
            _cfgKeyTabLabel = cfg.Bind("Settings", "KeyTabLabel", "\u30AD\u30FC\u8A2D\u5B9A",
                "Name shown on that tab. Empty = the name the game itself gives its third tab.");
            _cfgHudLv = cfg.Bind("Level", "EnemyLevelInBattle", true,
                "Shows 'Lv.N' above every enemy in battle.");
            _cfgAllyLv = cfg.Bind("Level", "AllyLevelInBattle", false,
                "Shows 'Lv.N' above your own characters in battle as well.");
            _cfgFormation = cfg.Bind("Level", "EnemyInfoBeforeBattle", true,
                "Shows the enemy levels and a guide level on the battle preparation screen.");
            _cfgEvent = cfg.Bind("Level", "InfoInRequestWindow", true,
                "Shows a recommended level (or 'no battle') next to the difficulty in the window of a map request.");
            _cfgExplore = cfg.Bind("Level", "InfoInExploration", true,
                "Shows the enemy levels and a guide level on the exploration screen.");
            _cfgDispatch = cfg.Bind("Level", "DispatchNumbers", true,
                "Shows the numbers (current / recommended) next to the recommended attributes of a dispatch request.");
            _cfgKeySheet = cfg.Bind("General", "KeySheet", true,
                "The key list key (F1) shows the key sheet: a picture of the keyboard with every key marked. false = the plain list in one of the game's message boxes.");
            _cfgResultNames = cfg.Bind("Layout", "ResultNames", true,
                "On the result screen of a request, keeps a long character name from running into the picture on its left and the 'LV' text on its right.");

            try { plugin.AddComponent<N2Driver>(); }
            catch (Exception e) { _log.LogWarning("No per-frame helper (" + e.GetType().Name + "): keys are still read while a game scene runs."); }

            foreach (Hook h in Hooks())
            {
                if (!h.Wanted()) continue;
                bool ok = Patch(harmony, h.Type, h.Method, h.Args, h.Prefix, h.Postfix);
                if (h.Feature == "KeyTab" && h.Needed && !ok) _keyTabBroken = true;
            }
            _keyTabHooked = _cfgKeyTab.Value && !_keyTabBroken;
        }

        // Every method of the game this file hooks, in one list (the offline check reads it too).
        internal sealed class Hook
        {
            public string Feature, Method, Prefix, Postfix;
            public Type Type;
            public Type[] Args = Type.EmptyTypes;
            public bool Needed;            // without it the whole feature stays off

            public bool Wanted()
            {
                switch (Feature)
                {
                    case "KeyTab": return _cfgKeyTab.Value && !_keyTabBroken;
                    case "Hud": return _cfgHudLv.Value || _cfgAllyLv.Value;
                    case "Formation": return _cfgFormation.Value;
                    case "Event": return _cfgEvent.Value;
                    case "Explore": return _cfgExplore.Value;
                    case "Dispatch": return _cfgDispatch.Value;
                    default: return false;
                }
            }
        }

        static bool _keyTabBroken;

        internal static Hook[] Hooks()
        {
            return new Hook[]
            {
                new Hook { Feature = "KeyTab", Type = typeof(SettingView), Method = "Init", Postfix = "SettingOpened", Needed = true },
                new Hook { Feature = "KeyTab", Type = typeof(SettingView), Method = "Register", Postfix = "SettingRegistered", Needed = true },
                new Hook { Feature = "KeyTab", Type = typeof(SettingView), Method = "Show", Postfix = "SettingOpened" },
                new Hook { Feature = "KeyTab", Type = typeof(SettingView), Method = "DefaultButtonOnClick", Prefix = "SettingDefaultClicked" },
                new Hook { Feature = "Hud", Type = typeof(CharacterHUDItem), Method = "Init", Args = new Type[] { typeof(ActorInfo) }, Postfix = "HudReady" },
                new Hook { Feature = "Formation", Type = typeof(CombatFormationView), Method = "Init", Postfix = "FormationReady" },
                new Hook { Feature = "Event", Type = typeof(DispatchEventDetailPanel), Method = "Init", Args = new Type[] { typeof(int) }, Postfix = "RequestReady" },
                new Hook { Feature = "Explore", Type = typeof(LevelView), Method = "UpdateLvInfo", Postfix = "ExplorationReady" },
                new Hook { Feature = "Dispatch", Type = typeof(RecommendAttributeItem), Method = "Init", Args = new Type[] { typeof(string), typeof(float) }, Postfix = "RecommendInit" },
                new Hook { Feature = "Dispatch", Type = typeof(RecommendAttributeItem), Method = "UpdateView", Args = new Type[] { typeof(float), typeof(float), typeof(bool) }, Postfix = "RecommendUpdated" },
            };
        }

        static bool Patch(Harmony harmony, Type type, string method, Type[] args, string prefix, string postfix)
        {
            try
            {
                var target = AccessTools.DeclaredMethod(type, method, args);
                if (target == null)
                {
                    _log.LogWarning("Not found in this game version: " + type.Name + "." + method + " (that addition is off).");
                    return false;
                }
                harmony.Patch(target,
                    prefix == null ? null : new HarmonyMethod(AccessTools.DeclaredMethod(typeof(Ui), prefix)),
                    postfix == null ? null : new HarmonyMethod(AccessTools.DeclaredMethod(typeof(Ui), postfix)));
                return true;
            }
            catch (Exception e)
            {
                _log.LogWarning("Could not hook " + type.Name + "." + method + " (that addition is off): " + e.Message);
                return false;
            }
        }

        // A feature that fails three times is left alone for the rest of the session.
        static bool Off(string feature)
        {
            int n;
            return _errors.TryGetValue(feature, out n) && n >= 3;
        }

        static void Failed(string feature, Exception e)
        {
            int n;
            _errors.TryGetValue(feature, out n);
            _errors[feature] = ++n;
            _log.LogWarning(feature + " failed (" + n + "/3): " + e);
        }

        // ------------------------------------------------------------------ small helpers

        static void Remember(Text like)
        {
            if (_font == null && like != null && like.font != null) _font = like.font;
        }

        static Font AnyFont()
        {
            if (_font != null) return _font;
            try
            {
                Text t = UObject.FindObjectOfType<Text>();
                if (t != null && t.font != null) _font = t.font;
            }
            catch (Exception) { }
            if (_font == null)
            {
                try
                {
                    var all = Resources.FindObjectsOfTypeAll<Font>();
                    if (all != null && all.Length > 0) _font = all[0];
                }
                catch (Exception) { }
            }
            return _font;
        }

        // A plain text label of our own, centred on its parent, never blocking clicks.
        static Text MakeText(Transform parent, string name, Font font, Vector2 pos, Vector2 size, int fontSize, TextAnchor align, Color color, bool fit)
        {
            GameObject go = new GameObject(name);
            go.layer = parent.gameObject.layer;
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            Vector2 mid = new Vector2(0.5f, 0.5f);
            rt.anchorMin = mid;
            rt.anchorMax = mid;
            rt.pivot = mid;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            rt.localScale = Vector3.one;
            Text t = go.AddComponent<Text>();
            t.font = font;
            t.fontSize = fontSize;
            t.alignment = align;
            t.color = color;
            t.supportRichText = true;
            t.raycastTarget = false;
            if (fit)
            {
                t.horizontalOverflow = HorizontalWrapMode.Wrap;
                t.verticalOverflow = VerticalWrapMode.Truncate;
                t.resizeTextForBestFit = true;
                t.resizeTextMinSize = Math.Min(11, fontSize);
                t.resizeTextMaxSize = fontSize;
            }
            else
            {
                t.horizontalOverflow = HorizontalWrapMode.Overflow;
                t.verticalOverflow = VerticalWrapMode.Overflow;
            }
            Outline o = go.AddComponent<Outline>();
            o.effectColor = new Color(0f, 0f, 0f, 0.85f);
            o.effectDistance = new Vector2(1.2f, -1.2f);
            return t;
        }

        static Text OwnText(Transform parent, string name)
        {
            Transform t = parent.Find(name);
            return t == null ? null : t.GetComponent<Text>();
        }

        static string LevelRange(int min, int max)
        {
            return min == max ? "Lv " + min : "Lv " + min + "\u301C" + max;
        }

        static string GuideText(LevelData.Info info)
        {
            return "<color=" + GoldHex + ">\u76EE\u5B89 Lv " + (info.Guide >= 99 ? "99+" : info.Guide.ToString()) + "</color>";
        }

        // ================================================================== level information

        // ---- battle: "Lv.N" above a character's bars
        public static void HudReady(CharacterHUDItem __instance, ActorInfo actorInfo)
        {
            const string feature = "Battle level label";
            if (Off(feature)) return;
            try
            {
                if (__instance == null || actorInfo == null) return;
                bool enemy = actorInfo.type == ActorType.Enemy;
                bool ally = actorInfo.type == ActorType.Ally;
                bool show = (enemy && _cfgHudLv.Value) || (ally && _cfgAllyLv.Value);
                Transform root = __instance.transform;
                Text label = OwnText(root, "N2_Lv");
                if (!show)
                {
                    if (label != null) label.gameObject.SetActive(false);
                    return;
                }
                if (label == null)
                {
                    Font font = AnyFont();
                    if (font == null) return;
                    label = MakeText(root, "N2_Lv", font, new Vector2(-46f, 35f), new Vector2(96f, 18f), 14, TextAnchor.MiddleLeft, Color.white, false);
                    label.fontStyle = FontStyle.Bold;
                }
                label.gameObject.SetActive(true);
                label.color = enemy ? Gold : Color.white;
                label.text = "Lv." + actorInfo.lv;
            }
            catch (Exception e) { Failed(feature, e); }
        }

        // ---- before a battle: the enemies of the battle that is about to start
        public static void FormationReady(CombatFormationView __instance)
        {
            const string feature = "Battle preparation info";
            if (Off(feature)) return;
            try
            {
                if (__instance == null) return;
                Transform root = __instance.transform;
                Transform panel = root.Find("Panel");
                if (panel == null) panel = root;
                Text label = OwnText(panel, "N2_Enemies");

                string text = FormationText();
                if (text == null)
                {
                    if (label != null) label.gameObject.SetActive(false);
                    return;
                }
                if (label == null)
                {
                    Text like = __instance.GetComponentInChildren<Text>(true);
                    Remember(like);
                    Font font = like != null && like.font != null ? like.font : AnyFont();
                    if (font == null) return;
                    // the free band at the top, between the screen title and the captain panel
                    label = MakeText(panel, "N2_Enemies", font, new Vector2(-105f, 455f), new Vector2(900f, 60f), 28, TextAnchor.MiddleLeft, Color.white, true);
                }
                label.gameObject.SetActive(true);
                label.text = text;
            }
            catch (Exception e) { Failed(feature, e); }
        }

        static string FormationText()
        {
            CombatDataManager data = CombatDataManager.Instance;
            if (data == null) return null;

            // What the game has just loaded for this battle is the truth; the table only adds
            // the guide level, and only when it describes the very same enemies.
            List<int> live = new List<int>();
            var enemies = data.EnemyList;
            if (enemies != null)
            {
                for (int i = 0; i < enemies.Count; i++)
                {
                    ActorInfo a = enemies[i];
                    if (a != null) live.Add(a.lv);
                }
            }
            LevelData.Info info = LevelData.Battle(data.BattleID);
            if (live.Count == 0)
            {
                if (!info.Any) return null;
                live.AddRange(info.Levels);
            }
            bool same = info.Any && SameLevels(live, info.Levels);
            int max = 0;
            List<string> parts = new List<string>();
            foreach (int lv in live)
            {
                parts.Add(lv.ToString());
                if (lv > max) max = lv;
            }
            string text = "\u6575 Lv " + string.Join("\u30FB", parts.ToArray());
            if (same) text += "\u3000\u3000" + GuideText(info);
            return text;
        }

        static bool SameLevels(List<int> a, List<int> b)
        {
            if (a.Count != b.Count) return false;
            List<int> x = new List<int>(a), y = new List<int>(b);
            x.Sort();
            y.Sort();
            for (int i = 0; i < x.Count; i++) if (x[i] != y[i]) return false;
            return true;
        }

        // ---- map: the window of one request.
        //      The game shows every kind of map event in DispatchEventDetailPanel (the class named
        //      EventDetailPanel is a leftover that nothing opens). A tag of our own goes to the
        //      right of the difficulty tag: a copy of the game's tag, so it looks the same.
        static GameObject _tagOwn;
        static RectTransform _tagSrc;
        static Text _tagLabel;
        static float _tagPad = 24f;
        static int _tagFrame = -1;
        const float TagGap = 8f;

        static Color Short { get { return new Color(1f, 0.62f, 0.5f, 1f); } }
        static Color Dim { get { return new Color(0.74f, 0.8f, 0.86f, 1f); } }

        public static void RequestReady(DispatchEventDetailPanel __instance)
        {
            const string feature = "Request window level";
            if (Off(feature)) return;
            try
            {
                if (__instance == null) return;
                Text diff = __instance.difficultyText;
                if (diff == null) return;
                Remember(diff);
                Image box = __instance.imgDifficulty;
                RectTransform src = box != null ? box.rectTransform : diff.rectTransform;
                Transform parent = src.parent;
                if (parent == null) return;

                Transform own = parent.Find("N2_Level");
                string text;
                Color color;
                if (!RequestTag(__instance.eventID, out text, out color))
                {
                    if (own != null) own.gameObject.SetActive(false);
                    _tagFrame = -1;
                    return;
                }
                Text label = own == null ? null : own.GetComponentInChildren<Text>(true);
                if (own == null || label == null)
                {
                    if (own != null) UObject.Destroy(own.gameObject);
                    own = NewTag(src, box != null, diff, out label);
                    if (own == null || label == null) return;
                }
                // the room around the text, measured on the game's own tag while it shows one
                if (box != null && src.gameObject.activeSelf && !string.IsNullOrEmpty(diff.text))
                {
                    float pad = src.rect.width - diff.preferredWidth;
                    if (pad >= 8f && pad <= 60f) _tagPad = pad;
                }
                own.gameObject.SetActive(true);
                label.text = text;
                label.color = color;
                _tagOwn = own.gameObject;
                _tagSrc = src;
                _tagLabel = label;
                _tagFrame = Time.frameCount;
                PlaceTag();
                if (!_tagLogged)
                {
                    _tagLogged = true;
                    _tagSettle = Time.frameCount + 20;
                    RectTransform o = own.GetComponent<RectTransform>();
                    _log.LogInfo("Request window tag: '" + text + "' beside " + parent.name + "/" + src.name
                        + " (" + (box != null ? "copy of the game's tag" : "plain text")
                        + (parent.GetComponent<LayoutGroup>() != null ? ", placed by the game's layout" : "")
                        + "), game tag " + src.rect.width.ToString("0") + "x" + src.rect.height.ToString("0")
                        + " at " + src.anchoredPosition.x.ToString("0") + "," + src.anchoredPosition.y.ToString("0")
                        + ", ours " + o.rect.width.ToString("0") + "x" + o.rect.height.ToString("0")
                        + " at " + o.anchoredPosition.x.ToString("0") + "," + o.anchoredPosition.y.ToString("0")
                        + ", text child of the tag: " + (diff.transform.parent == src.transform ? "yes" : "no") + ", sizes itself: " + (_tagFits ? "yes" : "no")
                        + ", font size " + label.fontSize + ".");
                }
            }
            catch (Exception e) { Failed(feature, e); }
        }

        static bool _tagLogged;

        static Transform NewTag(RectTransform src, bool isBox, Text diff, out Text label)
        {
            Transform parent = src.parent;
            GameObject go;
            if (isBox)
            {
                go = UObject.Instantiate(src.gameObject, parent, false);
                go.name = "N2_Level";
                try
                {
                    // a text that translates itself would write the difficulty back
                    var own = go.GetComponentsInChildren<L10nText>(true);
                    if (own != null) for (int i = 0; i < own.Length; i++) UObject.Destroy(own[i]);
                }
                catch (Exception) { }
                label = go.GetComponentInChildren<Text>(true);
                _tagFits = go.GetComponent<ContentSizeFitter>() != null;
                if (label == null)
                {
                    _tagFits = false;
                    Vector2 size = go.GetComponent<RectTransform>().rect.size;
                    label = MakeText(go.transform, "Text", diff.font, Vector2.zero, size, diff.fontSize, TextAnchor.MiddleCenter, Color.white, false);
                }
                else label.gameObject.SetActive(true);
            }
            else
            {
                label = MakeText(parent, "N2_Level", diff.font, Vector2.zero, new Vector2(120f, Math.Max(20f, src.rect.height)), diff.fontSize, TextAnchor.MiddleCenter, Color.white, false);
                go = label.gameObject;
                _tagFits = false;
            }
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.resizeTextForBestFit = false;
            label.raycastTarget = false;
            return go.transform;
        }

        // Puts our tag where the difficulty tag ends (or in its place when the request has none).
        // The game's tag only gets its width from its layout after the window was filled in (it
        // is still 0 wide at that moment), so this runs every frame while our tag is on screen
        // and only writes when something moved.
        static void PlaceTag()
        {
            if (_tagOwn == null || _tagSrc == null || _tagLabel == null) { _tagFrame = -1; return; }
            if (!_tagOwn.activeInHierarchy) return;
            RectTransform own = _tagOwn.GetComponent<RectTransform>();
            Transform parent = _tagSrc.parent;
            if (own == null || parent == null) { _tagFrame = -1; return; }

            if (!_tagFits)
            {
                // a copy that sizes itself like the game's tag needs no width from us
                float want = _tagLabel.preferredWidth + _tagPad;
                if (Math.Abs(own.rect.width - want) > 0.5f) own.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, want);
            }
            if (parent.GetComponent<LayoutGroup>() != null)
            {
                int index = _tagSrc.GetSiblingIndex() + 1;               // the layout does the rest
                if (own.GetSiblingIndex() != index) own.SetSiblingIndex(index);
                return;
            }
            bool shown = _tagSrc.gameObject.activeSelf;
            Rect r = _tagSrc.rect;
            Vector3 edge = parent.InverseTransformPoint(_tagSrc.TransformPoint(new Vector3(shown ? r.xMax : r.xMin, r.center.y, 0f)));
            float left = edge.x + (shown ? TagGap : 0f);
            Rect o = own.rect;
            Vector3 scale = own.localScale;
            Vector3 now = own.localPosition;
            float x = left + own.pivot.x * o.width * scale.x;
            float y = edge.y + (own.pivot.y - 0.5f) * o.height * scale.y;
            if (Math.Abs(now.x - x) > 0.25f || Math.Abs(now.y - y) > 0.25f) own.localPosition = new Vector3(x, y, now.z);
        }

        static bool _tagFits;

        static void TagTick()
        {
            if (Time.frameCount <= _tagFrame) return;
            try
            {
                PlaceTag();
                if (_tagSettle > 0 && Time.frameCount >= _tagSettle && _tagOwn != null && _tagSrc != null)
                {
                    // once per session: where things ended up after the game's layout ran
                    _tagSettle = 0;
                    RectTransform o = _tagOwn.GetComponent<RectTransform>();
                    Transform p = _tagSrc.parent;
                    Rect a = _tagSrc.rect, b = o.rect;
                    Vector3 a0 = p.InverseTransformPoint(_tagSrc.TransformPoint(new Vector3(a.xMin, a.center.y, 0f)));
                    Vector3 a1 = p.InverseTransformPoint(_tagSrc.TransformPoint(new Vector3(a.xMax, a.center.y, 0f)));
                    Vector3 b0 = p.InverseTransformPoint(o.TransformPoint(new Vector3(b.xMin, b.center.y, 0f)));
                    Vector3 b1 = p.InverseTransformPoint(o.TransformPoint(new Vector3(b.xMax, b.center.y, 0f)));
                    RectTransform pr = p.GetComponent<RectTransform>();
                    _log.LogInfo("Request window tag after layout: game tag x " + a0.x.ToString("0") + ".." + a1.x.ToString("0") + " y " + a0.y.ToString("0")
                        + " (shown: " + (_tagSrc.gameObject.activeInHierarchy ? "yes" : "no") + "), ours x " + b0.x.ToString("0") + ".." + b1.x.ToString("0") + " y " + b0.y.ToString("0")
                        + " (shown: " + (_tagOwn.activeInHierarchy ? "yes" : "no") + "), text '" + (_tagLabel != null ? _tagLabel.text : "") + "' needs " + (_tagLabel != null ? _tagLabel.preferredWidth.ToString("0") : "?")
                        + ", parent x " + (pr != null ? pr.rect.xMin.ToString("0") + ".." + pr.rect.xMax.ToString("0") : "?") + ".");
                }
            }
            catch (Exception e) { _tagFrame = -1; _tagSettle = 0; Failed("Request window level", e); }
        }

        static int _tagSettle;

        // What the tag says: a recommended level for requests with battles, a note for the others.
        internal static bool RequestTag(int eventId, out string text, out Color color)
        {
            text = null;
            color = Color.white;
            LevelData.Info info = LevelData.Event(eventId);
            if (info.Any)
            {
                text = "\u63A8\u5968Lv " + (info.Guide >= 99 ? "99+" : info.Guide.ToString());
                int mine = PlayerLevel();
                if (mine > 0) color = mine >= info.Guide ? Good : Short;
                return true;
            }
            if (LevelData.Tower(eventId))
            {
                text = "\u63A8\u5968Lv\uFF1D\u968E\u6570";       // enemy level = floor number
                return true;
            }
            if (LevelData.NoBattle(eventId))
            {
                text = "\u6226\u95D8\u306A\u3057";
                color = Dim;
                return true;
            }
            return false;                                           // dispatch: the game lists attributes instead
        }

        static int PlayerLevel()
        {
            try
            {
                CharacterModel model = CharacterModel.Instance;
                CharacterInfo player = model == null ? null : model.Player;
                return player == null ? 0 : player.lv;
            }
            catch (Exception) { return 0; }
        }

        // ---- exploration: the top bar of the exploration screen
        public static void ExplorationReady(LevelView __instance)
        {
            const string feature = "Exploration info";
            if (Off(feature)) return;
            try
            {
                if (__instance == null) return;
                Text name = __instance.lvNameText;
                if (name == null) return;
                Remember(name);
                Transform bar = name.transform.parent;
                if (bar == null) return;
                Text label = OwnText(bar, "N2_LvGuide");

                LevelData.Info info = LevelData.Level(__instance.LevelID);
                if (!info.Any)
                {
                    if (label != null) label.gameObject.SetActive(false);
                    return;
                }
                if (label == null)
                {
                    // the empty right end of the left half of the bar
                    label = MakeText(bar, "N2_LvGuide", name.font, new Vector2(-40f, 50f), new Vector2(170f, 70f), 22, TextAnchor.MiddleCenter, Color.white, true);
                }
                string text = "\u6575 " + LevelRange(info.Min, info.Max) + "\n" + GuideText(info);
                label.gameObject.SetActive(true);
                if (label.text != text) label.text = text;
            }
            catch (Exception e) { Failed(feature, e); }
        }

        // ---- dispatch: numbers next to the recommended attribute bars
        public static void RecommendInit(RecommendAttributeItem __instance, float rmdValue)
        {
            RecommendNumbers(__instance, -1f, rmdValue);
        }

        public static void RecommendUpdated(RecommendAttributeItem __instance, float value, float rmdValue)
        {
            RecommendNumbers(__instance, value, rmdValue);
        }

        static void RecommendNumbers(RecommendAttributeItem item, float value, float recommended)
        {
            const string feature = "Dispatch numbers";
            if (Off(feature)) return;
            try
            {
                if (item == null) return;
                Text name = item.attributeNameText;
                if (name == null) return;
                Remember(name);
                Transform row = item.transform;
                Text label = OwnText(row, "N2_Value");
                if (label == null)
                {
                    RectTransform n = name.rectTransform;
                    int size = name.fontSize > 4 ? Math.Max(14, name.fontSize - 2) : 18;
                    // right half of the row, on the line of the attribute name
                    label = MakeText(row, "N2_Value", name.font, new Vector2(95f, n.anchoredPosition.y), new Vector2(170f, 30f), size, TextAnchor.MiddleRight, Color.white, false);
                }
                string rec = recommended.ToString("0", CultureInfo.InvariantCulture);
                if (value < 0f)
                {
                    label.text = "\u63A8\u5968 " + rec;
                    label.color = Color.white;
                }
                else
                {
                    label.text = value.ToString("0", CultureInfo.InvariantCulture) + " / " + rec;
                    label.color = value >= recommended ? Good : Color.white;
                }
            }
            catch (Exception e) { Failed(feature, e); }
        }

        // ================================================================== key settings tab

        sealed class Row
        {
            public GameObject Go, Hot, Sel;
            public Text Name, Key, SelName, SelTip;
            public RectTransform KeyBg, KeyRt;
            public Vector2 KeyBgPos, KeyBgSize, KeyPos, KeySize;
            public Image KeyImage;
            public float KeyAlpha = 1f;        // the key cap as the game drew it
            public int Bind = -1;              // index for Plugin.KeyEntry, -1 = a fixed key of the game
            public string Label, FixedKey;
        }

        static readonly List<Row> _rows = new List<Row>();
        static SettingView _view;
        static Row _capture;
        static int _captureFrame, _pollFrame = -1, _blockFrame = -1;
        static float _captureTime;
        static string _captureNote;        // why the last key was refused, shown in the waiting row
        static Row _help;                  // the first row: how to use the list
        static int _helpSize = 22, _helpFitUntil = -1, _helpFitFrame = -1;
        static string _helpFitLog;

        // label, changeable key index (or -1), fixed key text, added by this plugin
        static readonly object[][] RowDefs =
        {
            new object[] { "\u30AA\u30FC\u30C8\u6226\u95D8 ON/OFF", 0, null, true },
            new object[] { "\u6226\u95D8\u901F\u5EA6\u306E\u5207\u308A\u66FF\u3048", 1, null, true },
            new object[] { "\u30C6\u30AD\u30B9\u30C8\u901F\u5EA6\u306E\u5207\u308A\u66FF\u3048", 2, null, true },
            new object[] { "\u30AD\u30FC\u4E00\u89A7\u3092\u8868\u793A", 3, null, true },
            new object[] { "\u9078\u629E\u80A2\u3092\u756A\u53F7\u3067\u9078\u3076", -1, NumberKeys, true },
            new object[] { "\u30AA\u30FC\u30C8\u9001\u308A ON/OFF", -1, "A", false },
            new object[] { "\u30AA\u30FC\u30C8\u9001\u308A\u3092\u89E3\u9664", -1, "Space", false },
            new object[] { "\u4F1A\u8A71\u30ED\u30B0", -1, "L", false },
            new object[] { "\u6B21\u306E\u9078\u629E\u80A2\u307E\u3067\u30B9\u30AD\u30C3\u30D7", -1, "H", false },
            new object[] { "\u6226\u95D8\u3092\u6700\u5F8C\u307E\u3067\u30B9\u30AD\u30C3\u30D7", -1, "F", false },
            new object[] { "\u30AF\u30A4\u30C3\u30AF\u30BB\u30FC\u30D6", -1, "P", false },
            new object[] { "\u30E1\u30CB\u30E5\u30FC\uFF0F\u9589\u3058\u308B", -1, "Esc", false },
        };

        const string NumberKeys = "1\u301C9";
        const string HelpText = "\u2605\u306E\u884C\u3092\u30AF\u30EA\u30C3\u30AF \u2192 \u65B0\u3057\u3044\u30AD\u30FC\u3092\u62BC\u3059\u3068\u5909\u66F4\u3067\u304D\u307E\u3059\u3002\u3000Esc\uFF1A\u3084\u3081\u308B\u3000Delete\uFF1A\u30AD\u30FC\u306A\u3057\u3000\uFF08\u2605\uFF1DMOD \u306E\u30AD\u30FC\u3001\u56FA\u5B9A\uFF1D\u30B2\u30FC\u30E0\u672C\u4F53\u306E\u30AD\u30FC\uFF09";
        // the same without the legend in brackets, for when the row is too narrow for the long one
        const string HelpTextShort = "\u2605\u306E\u884C\u3092\u30AF\u30EA\u30C3\u30AF \u2192 \u65B0\u3057\u3044\u30AD\u30FC\u3092\u62BC\u3059\u3068\u5909\u66F4\u3067\u304D\u307E\u3059\u3002\u3000Esc\uFF1A\u3084\u3081\u308B\u3000Delete\uFF1A\u30AD\u30FC\u306A\u3057";
        const string WaitText = "\u65B0\u3057\u3044\u30AD\u30FC\u3092\u62BC\u3057\u3066\u304F\u3060\u3055\u3044\u2026\u3000Esc\uFF1A\u3084\u3081\u308B\u3000Delete\uFF1A\u30AD\u30FC\u306A\u3057";

        static string TabLabel()
        {
            return _cfgKeyTabLabel == null ? "" : (_cfgKeyTabLabel.Value ?? "").Trim();
        }

        // true while the game should not see key presses (a key is being read for a setting, or the key sheet is open)
        internal static bool BlockGameKeys()
        {
            if (_capture != null || SheetShown) return true;
            return _blockFrame >= 0 && Time.frameCount <= _blockFrame;
        }

        // SettingView.Init / Show
        public static void SettingOpened(SettingView __instance)
        {
            const string feature = "Key settings tab";
            if (Off(feature)) return;
            try { SetupKeyTab(__instance); }
            catch (Exception e) { Failed(feature, e); }
        }

        // SettingView.Register: the game drops every listener of its tab buttons when the
        // screen closes, so ours is added again each time it registers its own.
        public static void SettingRegistered(SettingView __instance)
        {
            const string feature = "Key settings tab";
            if (Off(feature)) return;
            try
            {
                if (__instance == null) return;
                Button tab = __instance.touchButton;
                if (tab == null) return;
                SettingView view = __instance;
                tab.onClick.AddListener((UnityEngine.Events.UnityAction)(Action)(() => TabClicked(view)));
            }
            catch (Exception e) { Failed(feature, e); }
        }

        static void TabClicked(SettingView view)
        {
            const string feature = "Key settings tab";
            try
            {
                SetupKeyTab(view);
                HideApply(view);
            }
            catch (Exception e) { Failed(feature, e); }
        }

        // "Restore defaults" while the key tab is open: only the keys, and only ours.
        public static bool SettingDefaultClicked(SettingView __instance)
        {
            try
            {
                if (__instance == null || _rows.Count == 0 || Off("Key settings tab")) return true;
                if (__instance._selectType != SettingType.Touch) return true;
                EndCapture();
                for (int id = 0; id < 4; id++)
                {
                    ConfigEntry<string> entry = Plugin.KeyEntry(id);
                    if (entry != null) entry.Value = (string)entry.DefaultValue;
                }
                Plugin.ApplyKeyConfig();
                RefreshRows();
                Plugin.Say("\u30AD\u30FC\u8A2D\u5B9A\u3092\u521D\u671F\u5024\u306B\u623B\u3057\u307E\u3057\u305F");
                return false;
            }
            catch (Exception e)
            {
                Failed("Key settings tab", e);
                return true;
            }
        }

        // The line under the screen's title shows the setting the mouse was last over. The key tab has
        // none of the game's settings, so the line would keep a name from another tab ("frame rate limit");
        // while the key tab is open it shows the tab's name instead, and gets its old text back afterwards.
        static bool _tipOurs;
        static string _tipSaved, _tipShown;
        static int _tipFrame = -1;

        static void TipTick()
        {
            if (!_tipOurs && _rows.Count == 0) return;      // the tab has not been built yet
            int frame = Time.frameCount;
            if (frame == _tipFrame) return;
            _tipFrame = frame;
            try
            {
                SettingView view = _view;
                if (view == null) { _tipOurs = false; return; }
                Text tip = view.tooltipText;
                if (tip == null) { _tipOurs = false; return; }
                bool onTab = view.gameObject.activeInHierarchy && view._selectType == SettingType.Touch && !Off("Key settings tab");
                if (onTab)
                {
                    string label = TabLabel();
                    if (label.Length == 0) label = "\u30AD\u30FC\u8A2D\u5B9A";
                    string now = tip.text;
                    if (!_tipOurs)
                    {
                        _tipOurs = true;
                        _tipSaved = now;
                        _log.LogInfo("Key settings tab: the line under the title shows '" + label + "' while the tab is open (it had " + (now == null ? 0 : now.Length)
                            + " letters; shown: " + (tip.gameObject.activeInHierarchy && tip.enabled ? "yes" : "no") + ", alpha " + tip.color.a.ToString("0.##") + ", game's flag: " + (view._tooltipVisible ? "on" : "off") + ").");
                    }
                    if (now != label) tip.text = label;
                    _tipShown = label;
                }
                else if (_tipOurs)
                {
                    _tipOurs = false;
                    if (tip.text == _tipShown && _tipSaved != null) tip.text = _tipSaved;      // unless the game has written its own since
                }
            }
            catch (Exception e)
            {
                _tipOurs = false;
                Failed("Key settings tab", e);
            }
        }

        static void HideApply(SettingView view)
        {
            // The game shows its "apply" button on this tab but never gave it a function;
            // our changes are saved at once, so it would only confuse.
            Button apply = view.applyButton;
            if (apply != null && apply.gameObject.activeSelf) apply.gameObject.SetActive(false);
        }

        static void SetupKeyTab(SettingView view)
        {
            if (view == null) return;
            Button tab = view.touchButton;
            ScrollRect scroll = view.touchScrollView;
            if (tab == null || scroll == null) return;
            RectTransform content = scroll.content;
            if (content == null) return;

            if (!tab.gameObject.activeSelf) tab.gameObject.SetActive(true);

            if (content.Find("N2_Row_0") == null)
            {
                Relabel(tab);
                BuildRows(content);
                _view = view;
            }
            RefreshRows();
            if (view._selectType == SettingType.Touch) HideApply(view);
            // the row has its real width only after the game has laid the list out, so try for a while
            _helpFitUntil = Time.frameCount + 60;
            FitHelp();
        }

        // Keeps the first row's text inside the row: smaller letters first, then the shorter wording.
        // (The row's width depends on the screen and the font, and text that is too long is cut off at the edge.)
        static void FitHelp()
        {
            Row help = _help;
            if (help == null || help.Go == null || help.Name == null) { _helpFitUntil = -1; return; }
            int frame = Time.frameCount;
            if (frame == _helpFitFrame) return;
            _helpFitFrame = frame;
            if (Off("Key settings tab") || !help.Go.activeInHierarchy) return;
            try
            {
                Text text = help.Name;
                RectTransform row = help.Go.GetComponent<RectTransform>();
                RectTransform rt = text.rectTransform;
                if (row == null || rt == null) return;
                float rowScale = row.lossyScale.x, textScale = rt.lossyScale.x;
                if (row.rect.width <= 1f || rowScale <= 0f || textScale <= 0f) return;      // not laid out yet
                // room from the left edge of the text to the right edge of the row, in the text's own units
                Vector3 left = row.InverseTransformPoint(rt.TransformPoint(new Vector3(rt.rect.xMin, 0f, 0f)));
                float room = (row.rect.xMax - left.x) * rowScale / textScale - 28f;
                if (room < 120f) return;

                string wording = HelpText;
                int size = FitSize(text, wording, _helpSize, 18, room);
                if (size < 0)
                {
                    wording = HelpTextShort;
                    size = FitSize(text, wording, _helpSize, 12, room);
                    if (size < 0) size = 12;
                }
                if (text.text != wording) text.text = wording;
                if (text.fontSize != size) text.fontSize = size;
                help.Label = wording;

                string note = "room " + room.ToString("0") + ", " + (wording == HelpText ? "full" : "short") + " wording, font size " + size
                    + " (largest " + _helpSize + "), text width " + text.preferredWidth.ToString("0");
                if (note != _helpFitLog)
                {
                    _helpFitLog = note;
                    _log.LogInfo("Key settings tab: guide row fitted: " + note + ".");
                }
            }
            catch (Exception e) { Failed("Key settings tab", e); _helpFitUntil = -1; }
        }

        // The largest font size from 'largest' down to 'smallest' at which 'wording' is no wider than 'room'; -1 = none.
        static int FitSize(Text text, string wording, int largest, int smallest, float room)
        {
            string oldText = text.text;
            int oldSize = text.fontSize;
            int found = -1;
            text.text = wording;
            for (int size = largest; size >= smallest; size--)
            {
                text.fontSize = size;
                if (text.preferredWidth <= room) { found = size; break; }
            }
            text.text = oldText;
            text.fontSize = oldSize;
            return found;
        }

        static void Relabel(Button tab)
        {
            string label = TabLabel();
            if (label.Length == 0) return;
            var texts = tab.GetComponentsInChildren<Text>(true);
            if (texts == null) return;
            foreach (Text t in texts)
            {
                if (t == null) continue;
                Remember(t);
                // the game's localisation component would write its own name back
                L10nText l10n = t.GetComponent<L10nText>();
                if (l10n != null)
                {
                    l10n.enabled = false;
                    try { UObject.DestroyImmediate(l10n); }
                    catch (Exception) { UObject.Destroy(l10n); }
                }
                t.text = label;
            }
        }

        static void BuildRows(RectTransform content)
        {
            _rows.Clear();
            _capture = null;

            List<Transform> originals = new List<Transform>();
            for (int i = 0; i < content.childCount; i++) originals.Add(content.GetChild(i));
            Transform template = content.Find("Item_Hotkey_1");
            if (template == null && originals.Count > 0) template = originals[0];
            if (template == null) throw new InvalidOperationException("the key row template is missing");

            // first row: how to use the list
            Row help = NewRow(template, content, "N2_Row_0");
            help.Label = HelpText;
            if (help.Hot != null) help.Hot.SetActive(false);
            if (help.Name != null)
            {
                help.Name.text = HelpText;
                help.Name.horizontalOverflow = HorizontalWrapMode.Overflow;
                if (help.Name.fontSize > 22) help.Name.fontSize = 22;
                _helpSize = help.Name.fontSize;
            }
            _help = help;

            for (int i = 0; i < RowDefs.Length; i++)
            {
                object[] def = RowDefs[i];
                Row row = NewRow(template, content, "N2_Row_" + (i + 1));
                row.Bind = (int)def[1];
                row.FixedKey = (string)def[2];
                bool mod = (bool)def[3];
                row.Label = (mod ? "\u2605 " : "") + (string)def[0] + (row.Bind < 0 ? "\uFF08\u56FA\u5B9A\uFF09" : "");
                if (row.Name != null)
                {
                    row.Name.horizontalOverflow = HorizontalWrapMode.Overflow;
                    row.Name.text = row.Label;
                    if (row.Bind < 0)
                    {
                        Color c = row.Name.color;
                        row.Name.color = new Color(c.r, c.g, c.b, c.a * 0.7f);
                    }
                }
                if (row.Bind >= 0 && Plugin.KeyUsable(row.Bind))
                {
                    Button b = row.Go.AddComponent<Button>();
                    Transform bg = row.Go.transform.Find("Image_Bg");
                    Image image = bg == null ? null : bg.GetComponent<Image>();
                    if (image != null)
                    {
                        image.raycastTarget = true;
                        b.targetGraphic = image;
                    }
                    Row clicked = row;
                    b.onClick.AddListener((UnityEngine.Events.UnityAction)(Action)(() => RowClicked(clicked)));
                }
                _rows.Add(row);
            }

            foreach (Transform o in originals)
                if (o != null) o.gameObject.SetActive(false);
        }

        static Row NewRow(Transform template, RectTransform content, string name)
        {
            GameObject go = UObject.Instantiate(template.gameObject, content, false);
            go.name = name;
            go.SetActive(true);
            Transform t = go.transform;
            Row row = new Row();
            row.Go = go;
            row.Name = TextAt(t, "Text_Name");
            Transform hot = t.Find("Rect_HotKey");
            row.Hot = hot == null ? null : hot.gameObject;
            row.Key = TextAt(t, "Rect_HotKey/Text_Hotkey");
            if (row.Key == null) row.Key = TextAt(t, "Text_Hotkey");
            Transform keyBg = t.Find("Rect_HotKey/Image_KeyBg");
            if (keyBg == null) keyBg = t.Find("Image_KeyBg");
            row.KeyBg = keyBg == null ? null : keyBg.GetComponent<RectTransform>();
            Transform sel = t.Find("Rect_Select");
            row.Sel = sel == null ? null : sel.gameObject;
            row.SelName = TextAt(t, "Rect_Select/Text_Name");
            row.SelTip = TextAt(t, "Rect_Select/Text_Tip");
            if (row.Sel != null) row.Sel.SetActive(false);
            if (row.Hot != null) row.Hot.SetActive(true);
            if (row.Name != null) Remember(row.Name);

            if (row.KeyBg != null)
            {
                row.KeyBgPos = row.KeyBg.anchoredPosition;
                row.KeyBgSize = row.KeyBg.sizeDelta;
                Image img = row.KeyBg.GetComponent<Image>();
                row.KeyImage = img;
                if (img != null) row.KeyAlpha = img.color.a;
                if (img != null && img.sprite != null && img.sprite.border.sqrMagnitude > 0f) img.type = Image.Type.Sliced;
            }
            if (row.Key != null)
            {
                row.KeyRt = row.Key.rectTransform;
                row.KeyPos = row.KeyRt.anchoredPosition;
                row.KeySize = row.KeyRt.sizeDelta;
                row.Key.horizontalOverflow = HorizontalWrapMode.Overflow;
                row.Key.alignment = TextAnchor.MiddleCenter;
            }
            if (row.SelTip != null)
            {
                row.SelTip.horizontalOverflow = HorizontalWrapMode.Overflow;
                row.SelTip.alignment = TextAnchor.MiddleRight;
                row.SelTip.text = WaitText;
            }
            return row;
        }

        static Text TextAt(Transform root, string path)
        {
            Transform t = root.Find(path);
            return t == null ? null : t.GetComponent<Text>();
        }

        static void RefreshRows()
        {
            foreach (Row row in _rows)
            {
                if (row.Go == null) continue;
                bool waiting = row == _capture;
                string key;
                bool dim = false;
                if (row.Bind < 0) key = row.FixedKey == NumberKeys && !Plugin.NumberKeysOn ? "OFF" : row.FixedKey;
                else if (!Plugin.KeyUsable(row.Bind)) { key = "\u2015"; dim = true; }
                else
                {
                    KeyCode code = BoundKey(row.Bind);
                    key = code == KeyCode.None ? "\u306A\u3057" : KeyLabel(code);
                    dim = code == KeyCode.None;
                }
                if (row.Sel != null) row.Sel.SetActive(waiting);
                if (row.Hot != null) row.Hot.SetActive(!waiting);
                if (row.Name != null) row.Name.gameObject.SetActive(!waiting || row.Sel == null);
                if (row.SelName != null) row.SelName.text = row.Label;
                if (waiting && row.SelTip != null) row.SelTip.text = _captureNote ?? WaitText;
                if (row.Key == null) continue;
                row.Key.text = key ?? "";
                if (row.KeyBg != null)
                {
                    // the key cap grows to the left for long names (Space, F1, ...)
                    float want = Math.Max(row.KeyBgSize.x, row.Key.preferredWidth + 26f);
                    float grow = want - row.KeyBgSize.x;
                    row.KeyBg.sizeDelta = new Vector2(want, row.KeyBgSize.y);
                    row.KeyBg.anchoredPosition = new Vector2(row.KeyBgPos.x - grow / 2f, row.KeyBgPos.y);
                    row.KeyRt.sizeDelta = new Vector2(Math.Max(row.KeySize.x, want), row.KeySize.y);
                    row.KeyRt.anchoredPosition = new Vector2(row.KeyPos.x - grow / 2f, row.KeyPos.y);
                    if (row.KeyImage != null)
                    {
                        Color c = row.KeyImage.color;
                        row.KeyImage.color = new Color(c.r, c.g, c.b, dim ? row.KeyAlpha * 0.35f : row.KeyAlpha);
                    }
                }
            }
        }

        static void RowClicked(Row row)
        {
            const string feature = "Key settings tab";
            try
            {
                if (row == null || row.Go == null) return;
                if (_capture == row) { EndCapture(); return; }
                _capture = row;
                _captureNote = null;
                // otherwise Space / Enter would "press" the clicked row again
                try { UnityEngine.EventSystems.EventSystem es = UnityEngine.EventSystems.EventSystem.current; if (es != null) es.SetSelectedGameObject(null); }
                catch (Exception) { }
                _captureFrame = Time.frameCount;
                _captureTime = Time.unscaledTime;
                RefreshRows();
            }
            catch (Exception e) { Failed(feature, e); }
        }

        static void EndCapture()
        {
            if (_capture == null) return;
            _capture = null;
            _blockFrame = Time.frameCount;       // the key that ended it must not reach the game either
            RefreshRows();
        }

        // ================================================================== result screen of a request

        // A character's name and "LV n" share one row there. The game gives the name's box its real
        // width only after the row was arranged for a three-letter name, and the box grows around its
        // middle: a longer name runs over the picture on its left and over "LV n" on its right.
        // This gives the box its width first and has the game arrange the row again, so the name
        // starts at the row's left edge and "LV n" follows it. A name too long for the room above
        // the bar gets smaller letters. No game method is hooked: the screen is looked for from Poll.
        const int ResultNameSmallest = 14;
        static int _resultFrame = -1, _resultLogged;
        static bool _resultSeen;
        static readonly Dictionary<int, int> _resultTries = new Dictionary<int, int>();
        static readonly Dictionary<int, int> _resultSize = new Dictionary<int, int>();

        static void ResultTick()
        {
            const string feature = "Result screen names";
            if (_cfgResultNames == null || !_cfgResultNames.Value) return;
            int frame = Time.frameCount;
            if (frame == _resultFrame) return;
            _resultFrame = frame;
            if (!_resultSeen && frame % 3 != 0) return;        // looking for the screen: every third frame is enough
            if (Off(feature)) return;
            try
            {
                var items = UObject.FindObjectsOfType<DispatchResultCharacterItem>();
                if (items == null || items.Length == 0)
                {
                    if (_resultSeen)
                    {
                        _resultSeen = false;
                        _resultTries.Clear();
                        _resultSize.Clear();
                    }
                    return;
                }
                _resultSeen = true;
                foreach (DispatchResultCharacterItem item in items)
                    if (item != null) FitResultName(item);
            }
            catch (Exception e) { Failed(feature, e); }
        }

        static void FitResultName(DispatchResultCharacterItem item)
        {
            Text name = item.nameText, lv = item.lvText;
            if (name == null || lv == null || !name.gameObject.activeInHierarchy || string.IsNullOrEmpty(name.text)) return;
            RectTransform nrt = name.rectTransform, lrt = lv.rectTransform;
            Transform parent = nrt.parent;
            if (parent == null || lrt.parent == null || lrt.parent.GetInstanceID() != parent.GetInstanceID()) return;
            RectTransform row = parent.TryCast<RectTransform>();
            HorizontalLayoutGroup group = parent.GetComponent<HorizontalLayoutGroup>();
            if (row == null || group == null) return;              // not the row this was written for
            int id = item.GetInstanceID();
            int largest;
            if (!_resultSize.TryGetValue(id, out largest))
            {
                largest = name.fontSize;
                _resultSize[id] = largest;
            }

            float gap = group.spacing;
            float lvWidth = lv.gameObject.activeSelf ? lv.preferredWidth : 0f;
            // room for the name: from the row's left edge to the right end of the bar below it
            float nameRoom = 0f;
            Slider bar = item.expSlider;
            RectTransform brt = bar == null ? null : bar.GetComponent<RectTransform>();
            if (brt != null)
            {
                Vector3 right = row.InverseTransformPoint(brt.TransformPoint(new Vector3(brt.rect.xMax, 0f, 0f)));
                nameRoom = right.x - row.rect.xMin - gap - lvWidth;
            }

            float width = name.preferredWidth;
            bool fits = nameRoom < 60f || width <= nameRoom + 0.5f || name.fontSize <= ResultNameSmallest;
            float nameLeft = nrt.localPosition.x + nrt.rect.xMin - row.rect.xMin;
            float lvLeft = lrt.localPosition.x + lrt.rect.xMin - row.rect.xMin;
            if (fits && Mathf.Abs(nrt.rect.width - width) < 1f && nameLeft >= -1f && lvLeft >= nameLeft + width + gap - 1f) return;

            int tries;
            _resultTries.TryGetValue(id, out tries);
            if (tries >= 5) return;                                 // the game arranges it differently: leave it alone
            _resultTries[id] = tries + 1;

            float oldWidth = nrt.rect.width;
            if (!fits)
            {
                int size = FitSize(name, name.text, largest, ResultNameSmallest, nameRoom);
                if (size < 0) size = ResultNameSmallest;
                if (name.fontSize != size) name.fontSize = size;
                width = name.preferredWidth;
            }
            nrt.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            LayoutRebuilder.ForceRebuildLayoutImmediate(row);

            if (_resultLogged < 8)
            {
                _resultLogged++;
                float newLeft = nrt.localPosition.x + nrt.rect.xMin - row.rect.xMin;
                float newLv = lrt.localPosition.x + lrt.rect.xMin - row.rect.xMin;
                _log.LogInfo("Result screen: name row arranged again (" + name.text.Length + " letters): name box " + oldWidth.ToString("0") + " -> " + nrt.rect.width.ToString("0")
                    + ", name from " + nameLeft.ToString("0") + " -> " + newLeft.ToString("0") + ", LV from " + lvLeft.ToString("0") + " -> " + newLv.ToString("0")
                    + ", font size " + name.fontSize + " (largest " + largest + "), room for the name " + nameRoom.ToString("0") + ".");
            }
        }

        // Only in a test build (a second file gives it a body); otherwise the call below is compiled away.
        static partial void TestTick();

        // Once per frame (from the helper component and from the game's own key method).
        internal static void Poll()
        {
            ResultTick();
            SheetTick();
            TestTick();
            TipTick();
            if (_tagFrame >= 0) TagTick();
            if (_helpFitUntil >= 0)
            {
                if (Time.frameCount > _helpFitUntil) _helpFitUntil = -1;
                else FitHelp();
            }
            if (_capture == null) return;
            try
            {
                int frame = Time.frameCount;
                if (frame == _pollFrame) return;
                _pollFrame = frame;

                Row row = _capture;
                if (row.Go == null || !row.Go.activeInHierarchy) { EndCapture(); return; }      // tab or screen closed
                if (Time.unscaledTime - _captureTime > 20f) { EndCapture(); return; }
                if (frame <= _captureFrame) return;                                             // the click that started it
                if (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1)) { EndCapture(); return; }
                if (!Input.anyKeyDown) return;
                if (Input.GetKeyDown(KeyCode.Escape)) { EndCapture(); return; }
                if (Input.GetKeyDown(KeyCode.Delete) || Input.GetKeyDown(KeyCode.Backspace)) { Assign(row, KeyCode.None); return; }
                foreach (KeyCode code in Candidates())
                {
                    if (!Input.GetKeyDown(code)) continue;
                    Assign(row, code);
                    return;
                }
            }
            catch (Exception e)
            {
                _capture = null;
                Failed("Key settings tab", e);
            }
        }

        static void Assign(Row row, KeyCode code)
        {
            if (code != KeyCode.None)
            {
                if (Reserved(code))
                {
                    Refuse("\u300C" + KeyLabel(code) + "\u300D\u306F\u30B2\u30FC\u30E0\u672C\u4F53\u306E\u30AD\u30FC\u3067\u3059\u3002\u5225\u306E\u30AD\u30FC\u3092\u62BC\u3057\u3066\u304F\u3060\u3055\u3044\u3000Esc\uFF1A\u3084\u3081\u308B");
                    return;                      // keep waiting for another key
                }
                foreach (Row other in _rows)
                {
                    if (other == row || other.Bind < 0 || BoundKey(other.Bind) != code) continue;
                    Refuse("\u300C" + KeyLabel(code) + "\u300D\u306F\u300C" + (string)RowDefs[other.Bind][0] + "\u300D\u3067\u4F7F\u7528\u4E2D\u3067\u3059\u3002\u5225\u306E\u30AD\u30FC\u3092\u62BC\u3057\u3066\u304F\u3060\u3055\u3044\u3000Esc\uFF1A\u3084\u3081\u308B");
                    return;
                }
            }
            ConfigEntry<string> entry = Plugin.KeyEntry(row.Bind);
            if (entry == null) { EndCapture(); return; }
            entry.Value = code == KeyCode.None ? "None" : code.ToString();       // saved to the config file at once
            Plugin.ApplyKeyConfig();
            EndCapture();
            Plugin.Say((string)RowDefs[row.Bind][0] + "\uFF1A" + (code == KeyCode.None ? "\u30AD\u30FC\u306A\u3057" : KeyLabel(code)));
        }

        static void Refuse(string why)
        {
            _captureNote = why;
            _captureTime = Time.unscaledTime;        // give the player time to read it
            RefreshRows();
        }

        static KeyCode BoundKey(int id)
        {
            ConfigEntry<string> entry = Plugin.KeyEntry(id);
            string name = entry == null ? "" : (entry.Value ?? "").Trim();
            if (name.Length == 0) return KeyCode.None;
            if (name.Length == 1 && name[0] >= '0' && name[0] <= '9') name = "Alpha" + name;
            KeyCode code;
            return Enum.TryParse<KeyCode>(name, true, out code) && Enum.IsDefined(typeof(KeyCode), code) ? code : KeyCode.None;
        }

        // keys the game itself reads, and the number keys of this plugin
        internal static bool Reserved(KeyCode code)
        {
            switch (code)
            {
                case KeyCode.A:
                case KeyCode.Space:
                case KeyCode.L:
                case KeyCode.H:
                case KeyCode.P:
                case KeyCode.F:
                case KeyCode.Escape:
                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                    return true;
            }
            if (code >= KeyCode.Alpha1 && code <= KeyCode.Alpha9) return true;
            if (code >= KeyCode.Keypad1 && code <= KeyCode.Keypad9) return true;
            return false;
        }

        static KeyCode[] _candidates;

        internal static KeyCode[] Candidates()
        {
            if (_candidates != null) return _candidates;
            List<KeyCode> list = new List<KeyCode>();
            for (KeyCode c = KeyCode.A; c <= KeyCode.Z; c++) list.Add(c);
            for (KeyCode c = KeyCode.F1; c <= KeyCode.F12; c++) list.Add(c);
            for (KeyCode c = KeyCode.Alpha0; c <= KeyCode.Alpha9; c++) list.Add(c);
            for (KeyCode c = KeyCode.Keypad0; c <= KeyCode.KeypadPlus; c++) list.Add(c);
            list.AddRange(new KeyCode[]
            {
                KeyCode.Space, KeyCode.Return, KeyCode.KeypadEnter, KeyCode.Tab, KeyCode.BackQuote, KeyCode.Minus, KeyCode.Equals,
                KeyCode.LeftBracket, KeyCode.RightBracket, KeyCode.Backslash, KeyCode.Semicolon, KeyCode.Quote,
                KeyCode.Comma, KeyCode.Period, KeyCode.Slash,
                KeyCode.UpArrow, KeyCode.DownArrow, KeyCode.LeftArrow, KeyCode.RightArrow,
                KeyCode.Insert, KeyCode.Home, KeyCode.End, KeyCode.PageUp, KeyCode.PageDown,
                KeyCode.LeftShift, KeyCode.RightShift, KeyCode.LeftControl, KeyCode.RightControl, KeyCode.LeftAlt, KeyCode.RightAlt,
            });
            _candidates = list.ToArray();
            return _candidates;
        }

        // what is printed on the key cap
        internal static string KeyLabel(KeyCode code)
        {
            if (code >= KeyCode.Alpha0 && code <= KeyCode.Alpha9) return ((int)code - (int)KeyCode.Alpha0).ToString();
            if (code >= KeyCode.Keypad0 && code <= KeyCode.Keypad9) return "Num " + ((int)code - (int)KeyCode.Keypad0);
            switch (code)
            {
                case KeyCode.Escape: return "Esc";
                case KeyCode.Return: return "Enter";
                case KeyCode.KeypadEnter: return "Num Enter";
                case KeyCode.BackQuote: return "`";
                case KeyCode.Minus: return "-";
                case KeyCode.Equals: return "=";
                case KeyCode.LeftBracket: return "[";
                case KeyCode.RightBracket: return "]";
                case KeyCode.Backslash: return "\\";
                case KeyCode.Semicolon: return ";";
                case KeyCode.Quote: return "'";
                case KeyCode.Comma: return ",";
                case KeyCode.Period: return ".";
                case KeyCode.Slash: return "/";
                case KeyCode.UpArrow: return "\u2191";
                case KeyCode.DownArrow: return "\u2193";
                case KeyCode.LeftArrow: return "\u2190";
                case KeyCode.RightArrow: return "\u2192";
                case KeyCode.PageUp: return "PgUp";
                case KeyCode.PageDown: return "PgDn";
                case KeyCode.LeftShift: return "L Shift";
                case KeyCode.RightShift: return "R Shift";
                case KeyCode.LeftControl: return "L Ctrl";
                case KeyCode.RightControl: return "R Ctrl";
                case KeyCode.LeftAlt: return "L Alt";
                case KeyCode.RightAlt: return "R Alt";
                case KeyCode.KeypadPeriod: return "Num .";
                case KeyCode.KeypadDivide: return "Num /";
                case KeyCode.KeypadMultiply: return "Num *";
                case KeyCode.KeypadMinus: return "Num -";
                case KeyCode.KeypadPlus: return "Num +";
                default: return code.ToString();
            }
        }
    }

    // Lookups over the generated table (LevelData.g.cs).
    internal static partial class LevelData
    {
        internal sealed class Info
        {
            public readonly List<int> Levels = new List<int>();   // one entry per enemy
            public int Min, Max, Guide;
            public bool Explore;                                  // found through an exploration level
            public bool Any { get { return Levels.Count > 0; } }
        }

        static Dictionary<int, int[]> _battles, _eventBattles, _eventLevels, _levelBattles;

        static Dictionary<int, int[]> Map(int[][] rows)
        {
            Dictionary<int, int[]> map = new Dictionary<int, int[]>();
            foreach (int[] row in rows) if (row.Length > 0) map[row[0]] = row;
            return map;
        }

        static void Ready()
        {
            if (_battles != null) return;
            _eventBattles = Map(EventBattleRows);
            _eventLevels = Map(EventLevelRows);
            _levelBattles = Map(LevelBattleRows);
            _battles = Map(BattleRows);
        }

        // The guide level of an enemy is the higher of its own level and its stat level
        // (the main character's level with the same attribute total).
        static void Add(Info info, int battleId)
        {
            int[] row;
            if (!_battles.TryGetValue(battleId, out row)) return;
            for (int i = 1; i + 1 < row.Length; i += 2)
            {
                int lv = row[i], stat = row[i + 1];
                if (info.Levels.Count == 0 || lv < info.Min) info.Min = lv;
                if (lv > info.Max) info.Max = lv;
                info.Levels.Add(lv);
                int guide = Math.Min(99, Math.Max(lv, stat));
                if (guide > info.Guide) info.Guide = guide;
            }
        }

        static void AddAll(Info info, Dictionary<int, int[]> map, int key)
        {
            int[] row;
            if (!map.TryGetValue(key, out row)) return;
            for (int i = 1; i < row.Length; i++) Add(info, row[i]);
        }

        public static Info Battle(int battleId)
        {
            Ready();
            Info info = new Info();
            Add(info, battleId);
            return info;
        }

        public static Info Level(int levelId)
        {
            Ready();
            Info info = new Info();
            AddAll(info, _levelBattles, levelId);
            info.Explore = info.Any;
            return info;
        }

        public static bool NoBattle(int eventId) { return Array.IndexOf(EventNoBattleIds, eventId) >= 0; }

        public static bool Tower(int eventId) { return Array.IndexOf(EventTowerIds, eventId) >= 0; }

        public static Info Event(int eventId)
        {
            Ready();
            Info info = new Info();
            AddAll(info, _eventBattles, eventId);
            int[] levels;
            if (_eventLevels.TryGetValue(eventId, out levels))
            {
                for (int i = 1; i < levels.Length; i++)
                {
                    int before = info.Levels.Count;
                    AddAll(info, _levelBattles, levels[i]);
                    if (info.Levels.Count > before) info.Explore = true;
                }
            }
            return info;
        }
    }
}
