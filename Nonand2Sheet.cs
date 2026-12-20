// Nonand2Sheet.cs - the key sheet of Nonand2DialogKeys.
//
// The list key (F1) shows a picture of the keyboard over the game: the keys this plugin adds in
// gold, the game's own keys in blue, and both again as a list with what they do. The keys shown
// are the ones set right now. F1, Esc or a click closes it.
//
// It is drawn with plain Unity UI on a canvas of its own (rectangles, two small textures made
// here, the game's fonts), so it needs no part of any game screen and works on every screen.
// While it is open the game does not get key presses, the same way as while a key is being read
// on the key settings tab.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.UI;
using UObject = UnityEngine.Object;

namespace Nonand2DialogKeys
{
    internal static partial class Ui
    {
        const string SheetFeature = "Key sheet";
        static ConfigEntry<bool> _cfgKeySheet;
        static GameObject _sheetRoot;
        static int _sheetFrame = -1, _sheetOpenFrame = -1;
        static bool _sheetGameFonts, _sheetLogged;

        sealed class SheetKey { public KeyCode Code; public Image Cap; public Text Label; }
        sealed class SheetRow { public int Def; public Image Cap; public RectTransform CapRt; public Text Key, Name; }

        static readonly List<SheetKey> _sheetKeys = new List<SheetKey>();
        static readonly List<SheetRow> _sheetRows = new List<SheetRow>();
        static Text _sheetNote, _sheetInfo, _sheetClose;

        // true when the list key belongs to the sheet (otherwise the old message box shows the list)
        internal static bool KeySheetOn { get { return _cfgKeySheet != null && _cfgKeySheet.Value && !Off(SheetFeature); } }
        static bool SheetShown { get { return _sheetRoot != null && _sheetRoot.activeSelf; } }

        // colours, created on use (see Gold above)
        static Color SheetBlue { get { return new Color(0.53f, 0.77f, 1f, 1f); } }
        static Color SheetInk { get { return new Color(0.05f, 0.08f, 0.12f, 1f); } }
        static Color SheetPale { get { return new Color(0.86f, 0.91f, 0.96f, 1f); } }
        static Color SheetDim { get { return new Color(0.58f, 0.66f, 0.74f, 1f); } }
        static Color SheetKeyOff { get { return new Color(0.15f, 0.21f, 0.28f, 0.95f); } }

        // the keyboard as drawn: KeyCode names, "" = an empty place one key wide
        static readonly string[][] SheetLayout =
        {
            new string[] { "Escape", "", "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12" },
            new string[] { "BackQuote", "Alpha1", "Alpha2", "Alpha3", "Alpha4", "Alpha5", "Alpha6", "Alpha7", "Alpha8", "Alpha9", "Alpha0", "Minus", "Equals" },
            new string[] { "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "LeftBracket", "RightBracket" },
            new string[] { "A", "S", "D", "F", "G", "H", "J", "K", "L", "Semicolon", "Quote" },
            new string[] { "Z", "X", "C", "V", "B", "N", "M", "Comma", "Period", "Slash" },
            new string[] { "Space" },
        };
        static readonly float[] SheetIndent = { 0f, 0f, 0.5f, 0.8f, 1.3f, 3.4f };      // in key widths
        static readonly float[] SheetRowY = { 240f, 160f, 96f, 32f, -32f, -96f };
        const float SheetKeyW = 60f, SheetKeyH = 54f, SheetPitch = 66f, SheetLeft = -745f, SheetSpace = 6.3f;

        // ------------------------------------------------------------------ once per frame

        static void SheetTick()
        {
            if (_cfgKeySheet == null || !_cfgKeySheet.Value || Off(SheetFeature)) return;
            int frame = Time.frameCount;
            if (frame == _sheetFrame) return;
            _sheetFrame = frame;
            try
            {
                KeyCode key = BoundKey(3);
                if (SheetShown)
                {
                    if (frame <= _sheetOpenFrame) return;                  // the key press that opened it
                    if (Input.GetKeyDown(KeyCode.Escape) || (key != KeyCode.None && Input.GetKeyDown(key))
                        || Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1))
                        CloseSheet();
                    return;
                }
                if (key == KeyCode.None || _capture != null) return;
                if (!Input.anyKeyDown || !Input.GetKeyDown(key)) return;
                if (Typing()) return;                                      // a name is being typed: keys are text
                OpenSheet();
            }
            catch (Exception e)
            {
                Failed(SheetFeature, e);
                try { if (_sheetRoot != null) UObject.Destroy(_sheetRoot); } catch (Exception) { }
                _sheetRoot = null;
            }
        }

        static bool Typing()
        {
            try
            {
                UnityEngine.EventSystems.EventSystem es = UnityEngine.EventSystems.EventSystem.current;
                GameObject go = es == null ? null : es.currentSelectedGameObject;
                if (go == null) return false;
                InputField field = go.GetComponent<InputField>();
                if (field != null && field.isFocused) return true;
                TMPro.TMP_InputField tmp = go.GetComponent<TMPro.TMP_InputField>();
                return tmp != null && tmp.isFocused;
            }
            catch (Exception) { return false; }
        }

        internal static void OpenSheet()
        {
            // built with a stand-in font (the game's were not loaded yet): build it again
            if (_sheetRoot != null && !_sheetGameFonts && NamedFont("siyuan_songti") != null)
            {
                UObject.Destroy(_sheetRoot);
                _sheetRoot = null;
            }
            if (_sheetRoot == null) BuildSheet();
            RefreshSheet();
            _sheetRoot.SetActive(true);
            _sheetOpenFrame = Time.frameCount;
            if (!_sheetLogged)
            {
                _sheetLogged = true;
                _log.LogInfo("Key sheet: shown (" + _sheetKeys.Count + " keys drawn, " + _sheetRows.Count + " rows, " + (_sheetGameFonts ? "the game's fonts" : "a stand-in font") + ").");
            }
        }

        static void CloseSheet()
        {
            if (_sheetRoot != null) _sheetRoot.SetActive(false);
            _blockFrame = Time.frameCount;             // the key that closed it must not reach the game
        }

        // ------------------------------------------------------------------ drawing

        static Font NamedFont(string name)
        {
            try
            {
                var all = Resources.FindObjectsOfTypeAll<Font>();
                if (all == null) return null;
                foreach (Font f in all)
                    if (f != null && f.name == name) return f;
            }
            catch (Exception) { }
            return null;
        }

        // A white rounded square for nine-slicing: filled, or only its outline ('ring' pixels wide).
        static Sprite RoundSprite(int size, float radius, float ring)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            float half = size / 2f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float qx = Math.Abs(x + 0.5f - half) - (half - radius), qy = Math.Abs(y + 0.5f - half) - (half - radius);
                    float ox = Math.Max(qx, 0f), oy = Math.Max(qy, 0f);
                    float dist = (float)Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0f) - radius;      // < 0 inside
                    float a = Mathf.Clamp01(0.5f - dist);
                    if (ring > 0f) a *= Mathf.Clamp01(0.5f + dist + ring);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            float b = radius + 2f;
            Sprite sprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(b, b, b, b));
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        // One soft dot on a clear square, repeated over the panel like the game's dotted backgrounds.
        static Sprite DotSprite()
        {
            const int size = 16;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - size / 2f, dy = y + 0.5f - size / 2f;
                    float a = Mathf.Clamp01(2.6f - (float)Math.Sqrt(dx * dx + dy * dy));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            Sprite sprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        static RectTransform SheetBox(Transform parent, string name, float x, float y, float w, float h)
        {
            GameObject go = new GameObject(name);
            go.layer = parent.gameObject.layer;
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            Vector2 mid = new Vector2(0.5f, 0.5f);
            rt.anchorMin = mid;
            rt.anchorMax = mid;
            rt.pivot = mid;
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        static Image SheetImage(Transform parent, string name, float x, float y, float w, float h, Sprite sprite, Color color)
        {
            RectTransform rt = SheetBox(parent, name, x, y, w, h);
            Image image = rt.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            if (sprite != null) image.type = Image.Type.Sliced;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        static Text SheetText(Transform parent, string name, float x, float y, float w, float h, Font font, int size, TextAnchor align, Color color, string text)
        {
            RectTransform rt = SheetBox(parent, name, x, y, w, h);
            Text t = rt.gameObject.AddComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.alignment = align;
            t.color = color;
            t.supportRichText = false;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.text = text;
            return t;
        }

        // a square standing on its corner, the ornament of the game's headings
        static void SheetDiamond(Transform parent, float x, float y, float size, float alpha)
        {
            Image image = SheetImage(parent, "Diamond", x, y, size, size, null, new Color(0.8f, 0.87f, 0.94f, alpha));
            image.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        }

        static void BuildSheet()
        {
            _sheetKeys.Clear();
            _sheetRows.Clear();

            // the game's settings screen is set in its serif font throughout; the sans one is only the stand-in
            Font serif = NamedFont("siyuan_songti"), sans = NamedFont("siyuan_heiti");
            _sheetGameFonts = serif != null;
            if (serif == null) serif = sans != null ? sans : AnyFont();
            sans = serif;
            if (serif == null) throw new InvalidOperationException("no font is loaded yet");

            GameObject root = new GameObject("N2_KeySheet");
            root.SetActive(false);
            UObject.DontDestroyOnLoad(root);
            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 29000;
            CanvasScaler scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            root.AddComponent<GraphicRaycaster>();
            Transform top = root.transform;

            // everything behind it: darker, and not clickable
            Image dim = SheetImage(top, "Dim", 0f, 0f, 0f, 0f, null, new Color(0.01f, 0.03f, 0.06f, 0.8f));
            dim.rectTransform.anchorMin = Vector2.zero;
            dim.rectTransform.anchorMax = Vector2.one;
            dim.rectTransform.offsetMin = Vector2.zero;
            dim.rectTransform.offsetMax = Vector2.zero;
            dim.raycastTarget = true;

            Sprite fill = RoundSprite(32, 9f, 0f), frame = RoundSprite(32, 9f, 1.6f), dots = DotSprite();

            RectTransform panel = SheetBox(top, "Panel", 0f, 0f, 1580f, 900f);
            Transform p = panel;
            SheetImage(p, "Bg", 0f, 0f, 1580f, 900f, fill, new Color(0.043f, 0.082f, 0.125f, 0.97f));
            Image pattern = SheetImage(p, "Dots", 0f, 0f, 1560f, 880f, dots, new Color(0.7f, 0.82f, 0.95f, 0.05f));
            pattern.type = Image.Type.Tiled;
            SheetImage(p, "Frame", 0f, 0f, 1580f, 900f, frame, new Color(0.75f, 0.84f, 0.93f, 0.38f));

            // heading, as on the game's result screen: title between diamonds, a thin line below
            SheetText(p, "Title", 0f, 392f, 600f, 60f, serif, 46, TextAnchor.MiddleCenter, Color.white, "\u30AD\u30FC\u65E9\u898B\u8868");
            SheetDiamond(p, -215f, 392f, 17f, 0.6f);
            SheetDiamond(p, 215f, 392f, 17f, 0.6f);
            SheetDiamond(p, -262f, 392f, 8f, 0.45f);
            SheetDiamond(p, 262f, 392f, 8f, 0.45f);
            SheetImage(p, "Line", 0f, 348f, 1490f, 1.5f, null, new Color(0.8f, 0.87f, 0.94f, 0.32f));
            SheetDiamond(p, -745f, 348f, 8f, 0.6f);
            SheetDiamond(p, 745f, 348f, 8f, 0.6f);
            SheetDiamond(p, 0f, 348f, 10f, 0.75f);

            // what the two colours mean
            SheetImage(p, "LegendMod", -722f, 308f, 46f, 34f, fill, Gold);
            SheetText(p, "LegendModStar", -722f, 308f, 46f, 34f, sans, 20, TextAnchor.MiddleCenter, SheetInk, "\u2605");
            SheetText(p, "LegendModText", -385f, 308f, 600f, 34f, sans, 21, TextAnchor.MiddleLeft, SheetPale,
                "MOD \u304C\u8FFD\u52A0\u3057\u305F\u30AD\u30FC\uFF08\u8A2D\u5B9A\u753B\u9762\u3067\u5909\u66F4\u3067\u304D\u307E\u3059\uFF09");
            SheetImage(p, "LegendGame", -130f, 308f, 46f, 34f, fill, SheetBlue);
            SheetText(p, "LegendGameText", 207f, 308f, 600f, 34f, sans, 21, TextAnchor.MiddleLeft, SheetPale,
                "\u30B2\u30FC\u30E0\u672C\u4F53\u306E\u30AD\u30FC\uFF08\u56FA\u5B9A\uFF09");

            // the keyboard
            SheetImage(p, "BoardBg", -286f, 72f, 958f, 420f, fill, new Color(0.02f, 0.045f, 0.075f, 0.55f));
            SheetImage(p, "BoardFrame", -286f, 72f, 958f, 420f, frame, new Color(0.75f, 0.84f, 0.93f, 0.2f));
            for (int r = 0; r < SheetLayout.Length; r++)
            {
                float x = SheetLeft + SheetIndent[r] * SheetPitch;
                foreach (string name in SheetLayout[r])
                {
                    if (name.Length == 0) { x += SheetPitch; continue; }
                    KeyCode code;
                    if (!Enum.TryParse<KeyCode>(name, false, out code)) { x += SheetPitch; continue; }
                    float w = code == KeyCode.Space ? SheetSpace * SheetPitch - (SheetPitch - SheetKeyW) : SheetKeyW;
                    SheetKey key = new SheetKey();
                    key.Code = code;
                    key.Cap = SheetImage(p, "Key_" + name, x + w / 2f, SheetRowY[r], w, SheetKeyH, fill, SheetKeyOff);
                    string label = KeyLabel(code);
                    key.Label = SheetText(key.Cap.transform, "Text", 0f, 0f, w, SheetKeyH, sans, label.Length >= 3 && code != KeyCode.Space ? 17 : 23,
                        TextAnchor.MiddleCenter, SheetDim, label);
                    _sheetKeys.Add(key);
                    x += w + (SheetPitch - SheetKeyW);
                }
            }
            _sheetNote = SheetText(p, "Note", -440f, -168f, 600f, 30f, sans, 18, TextAnchor.MiddleLeft, SheetDim,
                "\u30C6\u30F3\u30AD\u30FC\u306E 1\u301C9 \u3067\u3082\u9078\u629E\u80A2\u3092\u9078\u3079\u307E\u3059");

            // how to change them
            SheetImage(p, "InfoBg", -286f, -262f, 958f, 104f, fill, new Color(0.11f, 0.17f, 0.24f, 0.8f));
            _sheetInfo = SheetText(p, "Info", -286f, -262f, 902f, 90f, sans, 21, TextAnchor.MiddleLeft, SheetPale, "");
            _sheetInfo.lineSpacing = 1.25f;

            // both kinds again, as lists
            float y = 240f;
            SheetText(p, "HeadMod", 535f, y, 600f, 36f, serif, 27, TextAnchor.MiddleLeft, Gold, "\u2605 MOD \u306E\u30AD\u30FC");
            y -= 47f;
            bool second = false;
            for (int i = 0; i < RowDefs.Length; i++)
            {
                bool mod = (bool)RowDefs[i][3];
                if (!mod && !second)
                {
                    second = true;
                    y -= 10f;
                    SheetText(p, "HeadGame", 535f, y, 600f, 36f, serif, 27, TextAnchor.MiddleLeft, SheetBlue, "\u30B2\u30FC\u30E0\u672C\u4F53\u306E\u30AD\u30FC");
                    y -= 47f;
                }
                SheetRow row = new SheetRow();
                row.Def = i;
                row.Cap = SheetImage(p, "RowCap_" + i, 283f, y, 96f, 36f, fill, mod ? Gold : SheetBlue);
                row.CapRt = row.Cap.rectTransform;
                row.Key = SheetText(row.Cap.transform, "Text", 0f, 0f, 96f, 36f, sans, 20, TextAnchor.MiddleCenter, SheetInk, "");
                row.Name = SheetText(p, "RowName_" + i, 0f, y, 400f, 36f, sans, 22, TextAnchor.MiddleLeft, SheetPale, "");
                _sheetRows.Add(row);
                y -= 44f;
            }

            _sheetClose = SheetText(p, "Close", 0f, -408f, 900f, 30f, sans, 19, TextAnchor.MiddleCenter, SheetDim, "");
            SheetDiamond(p, -260f, -408f, 7f, 0.4f);
            SheetDiamond(p, 260f, -408f, 7f, 0.4f);

            _sheetRoot = root;
        }

        // the keys as they are set right now
        static void RefreshSheet()
        {
            Dictionary<KeyCode, int> kind = new Dictionary<KeyCode, int>();        // 1 = the game's, 2 = this plugin's
            foreach (KeyCode code in new KeyCode[] { KeyCode.A, KeyCode.Space, KeyCode.L, KeyCode.H, KeyCode.F, KeyCode.P, KeyCode.Escape })
                kind[code] = 1;
            if (Plugin.NumberKeysOn)
                for (KeyCode c = KeyCode.Alpha1; c <= KeyCode.Alpha9; c++) kind[c] = 2;
            for (int id = 0; id < 4; id++)
            {
                KeyCode code = BoundKey(id);
                if (code != KeyCode.None && Plugin.KeyUsable(id)) kind[code] = 2;
            }
            foreach (SheetKey key in _sheetKeys)
            {
                int k;
                kind.TryGetValue(key.Code, out k);
                key.Cap.color = k == 2 ? Gold : (k == 1 ? SheetBlue : SheetKeyOff);
                key.Label.color = k == 0 ? SheetDim : SheetInk;
            }

            foreach (SheetRow row in _sheetRows)
            {
                object[] def = RowDefs[row.Def];
                int bind = (int)def[1];
                bool mod = (bool)def[3];
                string key, label = (string)def[0];
                bool off = false;
                if (bind < 0)
                {
                    key = (string)def[2];
                    if (key == NumberKeys && !Plugin.NumberKeysOn) { key = "OFF"; off = true; }
                }
                else if (!Plugin.KeyUsable(bind)) { key = "\u2015"; off = true; }
                else
                {
                    KeyCode code = BoundKey(bind);
                    key = code == KeyCode.None ? "\u306A\u3057" : KeyLabel(code);
                    off = code == KeyCode.None;
                    if (bind == 1 && !off) label += "\uFF08\u4ECA " + Plugin.BattleSpeedNote + "\uFF09";
                }
                row.Key.text = key;
                float w = Math.Max(96f, row.Key.preferredWidth + 26f);
                row.CapRt.sizeDelta = new Vector2(w, 36f);
                row.CapRt.anchoredPosition = new Vector2(235f + w / 2f, row.CapRt.anchoredPosition.y);
                row.Key.rectTransform.sizeDelta = new Vector2(w, 36f);
                Color cap = mod ? Gold : SheetBlue;
                row.Cap.color = off ? new Color(cap.r, cap.g, cap.b, 0.35f) : cap;
                row.Name.text = label;
                RectTransform name = row.Name.rectTransform;
                name.anchoredPosition = new Vector2(235f + Math.Max(w, 120f) + 18f + 200f, name.anchoredPosition.y);
                row.Name.color = off ? SheetDim : SheetPale;
            }

            if (_sheetNote != null) _sheetNote.gameObject.SetActive(Plugin.NumberKeysOn);
            if (_sheetInfo != null)
            {
                _sheetInfo.text = (KeyTabOn
                    ? "\u2605 \u306E\u30AD\u30FC\u306F\u3001\u8A2D\u5B9A\u753B\u9762\u306E\u300C" + KeyTabName + "\u300D\u30BF\u30D6\u3067\u597D\u304D\u306A\u30AD\u30FC\u306B\u5909\u3048\u3089\u308C\u307E\u3059\u3002"
                    : "\u2605 \u306E\u30AD\u30FC\u306F\u3001\u8A2D\u5B9A\u30D5\u30A1\u30A4\u30EB\u3067\u5909\u3048\u3089\u308C\u307E\u3059\u3002")
                    + "\n\u6570\u5B57\u30AD\u30FC 1\u301C9 \u3068\u30B2\u30FC\u30E0\u672C\u4F53\u306E\u30AD\u30FC\u306F\u56FA\u5B9A\u3067\u3059\u3002";
            }
            if (_sheetClose != null)
            {
                KeyCode list = BoundKey(3);
                _sheetClose.text = (list == KeyCode.None ? "" : KeyLabel(list) + "\u30FB") + "Esc\u30FB\u30AF\u30EA\u30C3\u30AF\u3067\u9589\u3058\u307E\u3059";
            }
        }
    }
}
