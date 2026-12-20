// Nonand2DialogKeys - BepInEx 6 (IL2CPP) plugin for "project_nonmp" (nonand2).
//
//   * Number keys 1-9 (top row and numpad) pick the dialogue choice with that number.
//   * Auto text advance: the game already toggles it with the A key (Space or a click
//     turns it off). The game switches it off again whenever a conversation ends; this
//     plugin switches it back on when the next conversation starts, so "auto" stays on
//     until the player turns it off.
//   * B toggles the game's own auto battle (the game only has a button for it).
//   * N changes the battle speed (Time.timeScale while a battle is running).
//   * T changes the text speed beyond the four steps of the game's settings screen.
//   * F1 shows the key sheet (Nonand2Sheet.cs); without it, the list of keys in one of the game's own message boxes.
//   * The game's settings screen gets a third tab where those keys can be changed
//     (Nonand2Ui.cs), and enemy levels / recommended values are shown on a few screens.
//
// Drop the built DLL into BepInEx\plugins. No other file is needed.
//
// Everything runs from one Harmony postfix on SceneController.Update (the method in which
// the game itself reads the A / Space keys) and only calls methods the game calls itself.
//
// The game's types are reached by reflection in this file, which lets the plugin switch a
// feature off cleanly when a game update removes something. (The screen additions in
// Nonand2Ui.cs use the generated interop types directly.)
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;

namespace Nonand2DialogKeys
{
    [BepInPlugin("nonand2.dialogkeys", "Nonand2 Dialog Keys", "1.4.1")]
    public class Plugin : BasePlugin
    {
        static ManualLogSource _log;
        static ConfigEntry<float> _cfgBattleSpeed;
        static ConfigEntry<int> _cfgTextSpeed;
        static ConfigEntry<string> _cfgAutoKey, _cfgSpeedKey, _cfgTextKey, _cfgListKey;

        static bool _numberKeys;
        static bool _keepAuto;
        static bool _messages;
        static bool _ignoreUnlock;
        static int _tickErrors;
        static int _actionErrors;

        // keys (null = feature off)
        static object[] _keyAutoBattle, _keyBattleSpeed, _keyTextSpeed, _keyList;
        static string _nameAutoBattle, _nameBattleSpeed, _nameTextSpeed, _nameList;

        // auto-advance bookkeeping
        static bool _prevAuto;
        static bool _prevRunning;
        static bool _restoreAuto;          // the game reset "auto" because a conversation ended
        static int _lastUserInputFrame = -1000;

        // battle speed
        static float[] _battleSteps;
        static float _battleSpeed = 1f;
        static float _appliedScale;        // the time scale this plugin set, 0 = it set none
        static bool _battleSpeedOn;

        // text speed (characters per second, 0 = the game's own setting)
        static int[] _textSteps;
        static int _textSpeed;
        static bool _textSpeedOn;
        static int _textTick;
        static IntPtr _textDm;

        public override void Load()
        {
            _log = Log;
            ConfigEntry<bool> cfgNumberKeys = Config.Bind("General", "NumberKeySelect", true,
                "Number keys 1-9 (top row and numpad) select the dialogue choice with that number.");
            ConfigEntry<bool> cfgKeepAuto = Config.Bind("General", "KeepAutoAcrossConversations", true,
                "Auto advance (A key) stays on for the following conversations until you turn it off with A, Space or a click.");
            _cfgListKey = Config.Bind("General", "KeyListKey", "F1",
                "Key that shows the list of keys. A Unity KeyCode name (F1, Tab, K, ...). None = off.");
            ConfigEntry<bool> cfgMessages = Config.Bind("General", "ShowMessages", true,
                "Show a short on-screen message when the battle speed or the text speed changes.");

            _cfgAutoKey = Config.Bind("Battle", "AutoBattleKey", "B",
                "Key that switches the game's auto battle on and off. None = off.");
            ConfigEntry<bool> cfgIgnoreUnlock = Config.Bind("Battle", "AutoBattleIgnoreUnlock", false,
                "false: the key does what the game's auto battle button does, so it works once the game has unlocked that button. " +
                "true: the key switches auto battle on even before the game unlocks it.");
            _cfgSpeedKey = Config.Bind("Battle", "SpeedKey", "N",
                "Key that steps through the battle speeds. None = off.");
            ConfigEntry<string> cfgSpeedSteps = Config.Bind("Battle", "SpeedSteps", "1,1.5,2,3",
                "Battle speeds the key steps through (1 = normal, allowed 0.25 to 8).");
            _cfgBattleSpeed = Config.Bind("Battle", "Speed", 1f,
                "Current battle speed. Changed by the key and remembered here.");

            _cfgTextKey = Config.Bind("Text", "SpeedKey", "T",
                "Key that steps through the text speeds. None = off.");
            ConfigEntry<string> cfgTextSteps = Config.Bind("Text", "SpeedSteps", "0,160,240,480",
                "Text speeds the key steps through, in characters per second. 0 = the speed chosen in the game's settings (its fastest is 120).");
            _cfgTextSpeed = Config.Bind("Text", "Speed", 0,
                "Current text speed in characters per second, 0 = the game's setting. Changed by the key and remembered here.");

            string[] problems = Game.Resolve();
            foreach (string p in problems) _log.LogWarning("Not found in this game version: " + p);

            _numberKeys = cfgNumberKeys.Value && Game.NumberKeysUsable;
            _keepAuto = cfgKeepAuto.Value && Game.KeepAutoUsable;
            _messages = cfgMessages.Value && Game.MessagesUsable;
            _ignoreUnlock = cfgIgnoreUnlock.Value;

            _battleSteps = ParseSpeeds(cfgSpeedSteps.Value);
            _battleSpeed = Clamp(_cfgBattleSpeed.Value, 0.25f, 8f);
            _textSteps = ParseTextSpeeds(cfgTextSteps.Value);
            _textSpeed = _cfgTextSpeed.Value < 0 ? 0 : _cfgTextSpeed.Value;
            ApplyKeyConfig();
            if (!_battleSpeedOn) _battleSpeed = 1f;
            if (!_textSpeedOn) _textSpeed = 0;

            Harmony harmony = new Harmony("nonand2.dialogkeys");
            // The screen additions (key settings tab, level information) stand on their own:
            // a problem there never stops the keys, and the other way round.
            try { Ui.Install(this, harmony, Config, _log); }
            catch (Exception e) { _log.LogWarning("Screen additions are off: " + e); }

            if (!Game.HookUsable)
            {
                _log.LogError("The key part does not fit this game version (game updated?). The keys are inactive.");
                return;
            }
            try
            {
                MethodInfo pre = typeof(Plugin).GetMethod("PreSceneUpdate", BindingFlags.Static | BindingFlags.Public);
                MethodInfo post = typeof(Plugin).GetMethod("PostSceneUpdate", BindingFlags.Static | BindingFlags.Public);
                harmony.Patch(Game.SceneUpdate, new HarmonyMethod(pre), new HarmonyMethod(post));
                _log.LogInfo("Ready. Number keys pick a choice: " + OnOff(_numberKeys) +
                             ". Keep auto advance (A key) across conversations: " + OnOff(_keepAuto) +
                             ". Auto battle key: " + KeyText(_keyAutoBattle, _nameAutoBattle) +
                             ". Battle speed key: " + KeyText(_keyBattleSpeed, _nameBattleSpeed) + " (now x" + Num(_battleSpeed) + ")" +
                             ". Text speed key: " + KeyText(_keyTextSpeed, _nameTextSpeed) + " (now " + (_textSpeed > 0 ? _textSpeed + " chars/s" : "game setting") + ")" +
                             ". Key list: " + KeyText(_keyList, _nameList) + ".");
            }
            catch (Exception e)
            {
                _log.LogError("Could not hook SceneController.Update. The plugin is inactive. " + e);
            }
        }

        // Reads the four key settings. Runs at start and again whenever the settings screen
        // changes a key. Speed features that are already running are never switched off here.
        internal static void ApplyKeyConfig()
        {
            _keyAutoBattle = Game.AutoBattleUsable ? ReadKey(_cfgAutoKey, out _nameAutoBattle) : null;
            _keyBattleSpeed = Game.BattleSpeedUsable ? ReadKey(_cfgSpeedKey, out _nameBattleSpeed) : null;
            _keyTextSpeed = Game.TextSpeedUsable ? ReadKey(_cfgTextKey, out _nameTextSpeed) : null;
            _keyList = Game.KeyListUsable ? ReadKey(_cfgListKey, out _nameList) : null;
            _battleSpeedOn = Game.BattleSpeedUsable && (_battleSpeedOn || _keyBattleSpeed != null || !Near(_battleSpeed, 1f));
            _textSpeedOn = Game.TextSpeedUsable && (_textSpeedOn || _keyTextSpeed != null || _textSpeed > 0);
        }

        // For the settings screen: the changeable keys, in display order.
        //   id 0 auto battle, 1 battle speed, 2 text speed, 3 key list
        internal static ConfigEntry<string> KeyEntry(int id)
        {
            switch (id)
            {
                case 0: return _cfgAutoKey;
                case 1: return _cfgSpeedKey;
                case 2: return _cfgTextKey;
                case 3: return _cfgListKey;
                default: return null;
            }
        }

        // false when this game version lacks what the key needs (then the row is shown as unavailable)
        internal static bool KeyUsable(int id)
        {
            switch (id)
            {
                case 0: return Game.AutoBattleUsable;
                case 1: return Game.BattleSpeedUsable;
                case 2: return Game.TextSpeedUsable;
                case 3: return Game.KeyListUsable || Ui.KeySheetOn;
                default: return false;
            }
        }

        internal static bool NumberKeysOn { get { return _numberKeys; } }
        internal static string BattleSpeedNote { get { return "x" + Num(_battleSpeed); } }

        static string OnOff(bool on) { return on ? "on" : "off"; }
        static string KeyText(object[] key, string name) { return key == null ? "off" : name; }
        static string Num(float v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }
        static bool Near(float a, float b) { return Math.Abs(a - b) < 0.01f; }
        static float Clamp(float v, float min, float max) { return v < min ? min : (v > max ? max : v); }

        static object[] ReadKey(ConfigEntry<string> entry, out string name)
        {
            name = (entry.Value ?? "").Trim();
            if (name.Length == 0 || string.Equals(name, "None", StringComparison.OrdinalIgnoreCase)) return null;
            object[] key = Game.ParseKey(name);
            if (key == null) _log.LogWarning("Config " + entry.Definition.Key + ": '" + name + "' is not a Unity KeyCode name. That key is off.");
            else name = key[0].ToString();
            return key;
        }

        static float[] ParseSpeeds(string text)
        {
            List<float> list = new List<float>();
            foreach (string part in (text ?? "").Split(','))
            {
                float v;
                if (float.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 0.25f && v <= 8f) list.Add(v);
            }
            if (list.Count < 2) return new float[] { 1f, 1.5f, 2f, 3f };
            return list.ToArray();
        }

        static int[] ParseTextSpeeds(string text)
        {
            List<int> list = new List<int>();
            foreach (string part in (text ?? "").Split(','))
            {
                int v;
                if (int.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) && v >= 0 && v <= 100000) list.Add(v);
            }
            if (list.Count < 2) return new int[] { 0, 160, 240, 480 };
            return list.ToArray();
        }

        // While the settings screen waits for a key, the game must not act on that key press
        // (Esc would close the screen, H would skip text ...). Everything else runs as usual.
        public static bool PreSceneUpdate()
        {
            try { return !Ui.BlockGameKeys(); }
            catch (Exception) { return true; }
        }

        public static void PostSceneUpdate(object __instance)
        {
            Ui.Poll();
            if (_tickErrors >= 5) return;      // something does not fit this game version: stay out of the way
            try
            {
                Tick(__instance);
            }
            catch (Exception e)
            {
                _tickErrors++;
                _log.LogError("Update failed (" + _tickErrors + "/5): " + e);
                if (_tickErrors >= 5) _log.LogError("Too many errors, the plugin switched itself off.");
            }
        }

        static void Tick(object sceneController)
        {
            object dm = Game.DialogManager();          // plain field read, never creates the manager

            if (_keepAuto && dm != null) KeepAuto(dm);
            if (_battleSpeedOn) ApplyBattleSpeed();
            if (_textSpeedOn && dm != null) ApplyTextSpeed(dm);

            if (!Game.AnyKeyDown()) return;
            if (Ui.BlockGameKeys()) return;                            // the settings screen is reading a key

            int digit = _numberKeys && dm != null ? Game.PressedDigit() : 0;
            bool auto = _keyAutoBattle != null && Game.KeyDown(_keyAutoBattle);
            bool speed = _keyBattleSpeed != null && Game.KeyDown(_keyBattleSpeed);
            bool text = _keyTextSpeed != null && Game.KeyDown(_keyTextSpeed);
            bool list = _keyList != null && Game.KeyDown(_keyList);
            if (digit == 0 && !auto && !speed && !text && !list) return;
            if (Game.InputFieldFocused(sceneController)) return;       // typing a name: keys are text

            try
            {
                if (digit > 0) SelectOption(dm, digit);
                if (auto) ToggleAutoBattle();
                if (speed) StepBattleSpeed();
                if (text) StepTextSpeed(dm);
                if (list) ShowKeyList();
            }
            catch (Exception e)
            {
                if (_actionErrors++ < 5) _log.LogError("Key action failed: " + e);
            }
        }

        // ------------------------------------------------------------------ auto advance

        static void KeepAuto(object dm)
        {
            bool auto = Game.AutoAdvance(dm);
            if (!auto && !_prevAuto && !_restoreAuto) return;     // nothing going on: the usual case

            bool running = Game.DialogueRunning(dm);

            // The ways the player turns auto off: A, Space, or clicking the text box.
            if (Game.KeyDown(Game.KeyA) || Game.KeyDown(Game.KeySpace) || Game.MouseHeldOrReleased())
                _lastUserInputFrame = Game.FrameCount();

            if (auto)
            {
                _restoreAuto = false;
            }
            else if (_prevAuto)
            {
                // Auto was just switched off. By whom?
                if (!running)
                    _restoreAuto = true;                                        // the game: the conversation ended
                else if (Game.FrameCount() - _lastUserInputFrame <= 2)
                    _restoreAuto = false;                                       // the player
                // otherwise a script or the shop switched it off on purpose: leave it alone
            }

            if (_restoreAuto && running && !_prevRunning)
            {
                // A new conversation starts: put auto back, except in the shop, which wants it off.
                _restoreAuto = false;
                if (!Game.AnyActive(Game.ShopViewType))
                {
                    Game.SetAutoAdvance(dm, true);
                    auto = true;
                }
            }

            _prevAuto = auto;
            _prevRunning = running;
        }

        // ------------------------------------------------------------------ number keys

        static void SelectOption(object dm, int n)
        {
            // The normal choice list first, then any other choice list on screen.
            object main = Game.NormalOptionPresenter(dm);
            if (TrySelect(main, n, true)) return;
            if (!Game.DialogueRunning(dm)) return;

            IntPtr mainPtr = Game.PointerOf(main);
            foreach (object p in Game.FindObjects(Game.NinoPresenterType, false))
            {
                if (Game.PointerOf(p) == mainPtr) continue;
                if (TrySelect(p, n, true)) return;
            }
            foreach (object p in Game.FindObjects(Game.CenterPresenterType, false))
            {
                if (TrySelect(p, n, false)) return;
            }
        }

        // Choices carry a visible number ("1", "2", ...): that number is the key.
        // Choices without a visible number (special style, and the centre-screen list)
        // get the numbers after the highest one shown, in display order.
        static bool TrySelect(object presenter, int n, bool nino)
        {
            if (!Game.Alive(presenter) || !Game.ActiveAndEnabled(presenter)) return false;
            List<object> shown = Game.ShownOptions(presenter, nino);
            if (shown.Count == 0) return false;

            object pick = null;
            int maxLabel = 0;
            int[] labels = new int[shown.Count];
            for (int i = 0; i < shown.Count; i++)
            {
                labels[i] = nino ? Game.VisibleLabel(shown[i]) : 0;
                if (labels[i] > maxLabel) maxLabel = labels[i];
                if (labels[i] == n && pick == null) pick = shown[i];
            }
            if (pick == null && n > maxLabel)
            {
                int next = maxLabel;
                for (int i = 0; i < shown.Count; i++)
                {
                    if (labels[i] > 0) continue;
                    next++;
                    if (next == n) { pick = shown[i]; break; }
                }
            }
            if (pick == null) return false;

            // Same as a left click on the choice (OnPointerClick). The game's own checks
            // (still fading in, locked, already chosen) are inside InvokeOptionSelected.
            Game.InvokeOptionSelected(pick, nino);
            return true;
        }

        // ------------------------------------------------------------------ auto battle

        // The game has auto battle, but only as a button on the player's turn panel.
        static void ToggleAutoBattle()
        {
            object cm = Game.CombatManager();
            if (cm == null) return;                              // not in a battle
            object panel = Game.TurnPanel();                     // found even while it is hidden

            if (Game.IsAutoBattle(cm))
            {
                // Switching off is always allowed.
                Game.ToggleAutoBattle(cm);
                if (panel != null) Game.RefreshAutoBattleButton(panel);
                return;
            }

            // Switching on: only where the game's own battle hot key (F) would work, that is
            // on the player's turn with the panel on screen and no conversation or menu open.
            if (panel == null || !Game.AutoBattleButtonUsable(panel)) return;
            if (_ignoreUnlock)
            {
                Game.ToggleAutoBattle(cm);
                Game.RefreshAutoBattleButton(panel);
            }
            else
            {
                Game.ClickAutoBattleButton(panel);               // the button's own handler, with its unlock check
            }
        }

        // ------------------------------------------------------------------ battle speed

        static void StepBattleSpeed()
        {
            int at = 0;
            for (int i = 0; i < _battleSteps.Length; i++)
                if (Math.Abs(_battleSteps[i] - _battleSpeed) < Math.Abs(_battleSteps[at] - _battleSpeed)) at = i;
            _battleSpeed = _battleSteps[(at + 1) % _battleSteps.Length];
            _cfgBattleSpeed.Value = _battleSpeed;
            bool inBattle = Game.CombatManager() != null;
            Say("\u6226\u95D8\u901F\u5EA6 x" + Num(_battleSpeed) + (inBattle ? "" : "\uFF08\u6226\u95D8\u4E2D\u3060\u3051\u52B9\u304D\u307E\u3059\uFF09"));
        }

        // Runs every frame. The plugin only ever replaces the normal speed (1) or its own
        // value, so a pause (0) and any other tool's speed are left alone.
        static void ApplyBattleSpeed()
        {
            bool wantFast = !Near(_battleSpeed, 1f);
            if (!wantFast && _appliedScale == 0f) return;          // the usual case: nothing to do

            float want = wantFast && Game.CombatManager() != null ? _battleSpeed : 1f;
            if (Near(want, 1f) && _appliedScale == 0f) return;

            float cur = Game.TimeScale();
            if (Near(want, 1f))
            {
                if (Near(cur, _appliedScale)) Game.SetTimeScale(1f);   // the battle ended: back to normal
                _appliedScale = 0f;
                return;
            }
            if (Near(cur, want)) { _appliedScale = want; return; }
            if (Near(cur, 1f) || (_appliedScale != 0f && Near(cur, _appliedScale)))
            {
                Game.SetTimeScale(want);
                _appliedScale = want;
            }
        }

        // ------------------------------------------------------------------ text speed

        static void StepTextSpeed(object dm)
        {
            int at = 0;
            for (int i = 0; i < _textSteps.Length; i++)
                if (_textSteps[i] == _textSpeed) at = i;
            _textSpeed = _textSteps[(at + 1) % _textSteps.Length];
            _cfgTextSpeed.Value = _textSpeed;
            if (dm != null)
            {
                if (_textSpeed > 0) Game.SetTextSpeed(dm, _textSpeed);
                else Game.RestoreTextSpeed(dm);                    // the speed from the game's settings
            }
            Say(_textSpeed > 0
                ? "\u30C6\u30AD\u30B9\u30C8\u901F\u5EA6\uFF1A" + _textSpeed + " \u6587\u5B57/\u79D2"
                : "\u30C6\u30AD\u30B9\u30C8\u901F\u5EA6\uFF1A\u30B2\u30FC\u30E0\u306E\u8A2D\u5B9A");
        }

        // The game sets its own speed again when a scene loads or the settings change, so
        // look twice a second and put the chosen speed back.
        static void ApplyTextSpeed(object dm)
        {
            if (_textSpeed <= 0) return;
            IntPtr p = Game.PointerOf(dm);
            if (p == _textDm && ++_textTick < 30) return;
            _textDm = p;
            _textTick = 0;
            int cur = Game.CurrentTextSpeed(dm);
            if (cur >= 0 && cur != _textSpeed) Game.SetTextSpeed(dm, _textSpeed);
        }

        // ------------------------------------------------------------------ key list

        static void ShowKeyList()
        {
            if (Ui.KeySheetOn) return;                             // the key sheet reads the key itself, on every screen
            if (Game.AnyActive(Game.TipsDialogType)) return;       // already open
            const string star = " \u2605";
            List<string> l = new List<string>();
            l.Add("\u3010\u4F1A\u8A71\u3011");
            l.Add("A\uFF1A\u30AA\u30FC\u30C8\u9001\u308A ON/OFF\u3000Space\uFF1A\u30AA\u30FC\u30C8\u89E3\u9664");
            l.Add("L\uFF1A\u4F1A\u8A71\u30ED\u30B0\u3000H\uFF1A\u6B21\u306E\u9078\u629E\u80A2\u307E\u3067\u30B9\u30AD\u30C3\u30D7");
            if (_numberKeys) l.Add("1\uFF5E9\uFF1A\u9078\u629E\u80A2\u3092\u9078\u3076" + star);
            if (_keyTextSpeed != null) l.Add(_nameTextSpeed + "\uFF1A\u30C6\u30AD\u30B9\u30C8\u901F\u5EA6\u306E\u5207\u308A\u66FF\u3048" + star);
            l.Add("\u3010\u6226\u95D8\u3011");
            if (_keyAutoBattle != null) l.Add(_nameAutoBattle + "\uFF1A\u30AA\u30FC\u30C8\u6226\u95D8 ON/OFF" + star);
            if (_keyBattleSpeed != null) l.Add(_nameBattleSpeed + "\uFF1A\u6226\u95D8\u901F\u5EA6\u306E\u5207\u308A\u66FF\u3048\uFF08\u4ECA x" + Num(_battleSpeed) + "\uFF09" + star);
            l.Add("F\uFF1A\u6226\u95D8\u3092\u6700\u5F8C\u307E\u3067\u30B9\u30AD\u30C3\u30D7");
            l.Add("\u3010\u305D\u306E\u4ED6\u3011");
            l.Add("P\uFF1A\u30AF\u30A4\u30C3\u30AF\u30BB\u30FC\u30D6\u3000Esc\uFF1A\u30E1\u30CB\u30E5\u30FC\uFF0F\u9589\u3058\u308B");
            l.Add(_nameList + "\uFF1A\u3053\u306E\u30AD\u30FC\u4E00\u89A7" + star);
            l.Add("\u2605\uFF1DMOD \u3067\u8FFD\u52A0\u3057\u305F\u30AD\u30FC");
            if (Ui.KeyTabOn) l.Add("\u2605\u306E\u30AD\u30FC\u306F\u8A2D\u5B9A\u753B\u9762\u306E\u300C" + Ui.KeyTabName + "\u300D\u3067\u5909\u66F4\u3067\u304D\u307E\u3059");
            Game.Popup(string.Join("\n", l.ToArray()), "\u30AD\u30FC\u4E00\u89A7");
        }

        // A short message in the game's own "tips" style. Never important enough to fail on.
        internal static void Say(string text)
        {
            if (!_messages) return;
            try { Game.Tips(text); }
            catch (Exception) { _messages = false; }
        }
    }

    // Everything the plugin touches in the game, looked up once by name.
    public static class Game
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        static readonly object[] NoArgs = new object[0];
        static readonly object[] Zero = new object[] { 0 };
        static readonly object[] True = new object[] { true };
        static readonly object[] False = new object[] { false };

        static List<string> _problems;

        public static MethodInfo SceneUpdate;
        public static Type NinoPresenterType, CenterPresenterType, ShopViewType, TurnPanelType, TipsDialogType;
        public static object[] KeyA, KeySpace;
        static object[][] _alphaKeys, _keypadKeys;
        static Type _keyCodeType;

        static MethodInfo _inputFieldFocused;
        static MethodInfo _dmInstance, _dmRunner, _dmAuto, _dmNormalOption, _dmSetAuto, _dmHideValueCheck;
        static MethodInfo _dmSetTextSpeed, _dmInitTextSpeed, _dmNormalLine, _lineSpeed;
        static MethodInfo _runnerIsRunning;
        static MethodInfo _ninoViews, _ninoCount, _ninoItem, _ninoIndexText, _ninoIsValueCheck, _ninoInvoke;
        static MethodInfo _centerViews, _centerCount, _centerItem, _centerInvoke;
        static MethodInfo _cmInstance, _cmIsAuto, _cmToggleAuto;
        static MethodInfo _panelAutoButton, _panelHotkeyUsable, _panelClickAuto, _panelRefreshAuto;
        static MethodInfo _vmInstance, _vmTips, _vmPopup;
        static MethodInfo _gameObject, _activeInHierarchy, _isActiveAndEnabled, _text, _objAlive, _findObjects, _findObjectsAll, _il2cppTypeFrom;
        static MethodInfo _keyDown, _mouseButton, _mouseButtonUp, _anyKeyDown, _frameCount, _timeScaleGet, _timeScaleSet;

        public static bool HookUsable, NumberKeysUsable, KeepAutoUsable;
        public static bool AutoBattleUsable, BattleSpeedUsable, TextSpeedUsable, KeyListUsable, MessagesUsable;

        // ---- lookup ----------------------------------------------------------------

        // Returns what could not be found (empty when everything fits). Calls nothing in the game.
        public static string[] Resolve()
        {
            _problems = new List<string>();

            Type tScene = FindType("Assembly-CSharp", "SceneController");
            Type tDm = FindType("Assembly-CSharp", "DialogManager");
            NinoPresenterType = FindType("Assembly-CSharp", "NinoOptionsPresenter");
            Type tNinoItem = FindType("Assembly-CSharp", "NinoOptionItem");
            CenterPresenterType = FindType("Assembly-CSharp", "CenterOptionsPresenter");
            Type tCenterItem = FindType("Assembly-CSharp", "CenterOptionItem");
            ShopViewType = FindType("Assembly-CSharp", "Script.View.Shop.ShopView");
            Type tCombat = FindType("Assembly-CSharp", "CombatManager");
            TurnPanelType = FindType("Assembly-CSharp", "PlayerTurnPanel");
            Type tViews = FindType("Assembly-CSharp", "ViewManager");
            TipsDialogType = FindType("Assembly-CSharp", "TipsDialogPopup");
            Type tInput = FindType("UnityEngine.InputLegacyModule", "UnityEngine.Input");
            Type tKeyCode = FindType("UnityEngine.CoreModule", "UnityEngine.KeyCode");
            Type tTime = FindType("UnityEngine.CoreModule", "UnityEngine.Time");
            Type tObject = FindType("UnityEngine.CoreModule", "UnityEngine.Object");
            Type tComponent = FindType("UnityEngine.CoreModule", "UnityEngine.Component");
            Type tGameObject = FindType("UnityEngine.CoreModule", "UnityEngine.GameObject");
            Type tBehaviour = FindType("UnityEngine.CoreModule", "UnityEngine.Behaviour");
            _keyCodeType = tKeyCode;

            SceneUpdate = Method(tScene, "Update");
            _inputFieldFocused = Method(tScene, "IsAnyInputFieldFocused");

            _dmInstance = Getter(tDm, "_instance");
            _dmRunner = Getter(tDm, "dialogueRunner");
            _dmAuto = Getter(tDm, "AutoAdvance");
            _dmNormalOption = Getter(tDm, "_normalOption");
            _dmSetAuto = Method(tDm, "SetAutoAdvance", typeof(bool));
            _dmHideValueCheck = Method(tDm, "HideValueCheckPanel");
            _runnerIsRunning = Getter(_dmRunner == null ? null : _dmRunner.ReturnType, "IsDialogueRunning");

            _dmSetTextSpeed = Method(tDm, "SetTextSpeed", typeof(int));
            _dmInitTextSpeed = Method(tDm, "InitTextSpeed");
            _dmNormalLine = Getter(tDm, "_normalLine");
            _lineSpeed = Getter(_dmNormalLine == null ? null : _dmNormalLine.ReturnType, "typewriterEffectSpeed");

            _ninoViews = Getter(NinoPresenterType, "optionViews");
            _ninoCount = Getter(_ninoViews == null ? null : _ninoViews.ReturnType, "Count");
            _ninoItem = Method(_ninoViews == null ? null : _ninoViews.ReturnType, "get_Item", typeof(int));
            _ninoIndexText = Getter(tNinoItem, "indexText");
            _ninoIsValueCheck = Getter(tNinoItem, "isValueCheckItem");
            _ninoInvoke = Method(tNinoItem, "InvokeOptionSelected");
            _text = Getter(_ninoIndexText == null ? null : _ninoIndexText.ReturnType, "text");

            _centerViews = Getter(CenterPresenterType, "optionViews");
            _centerCount = Getter(_centerViews == null ? null : _centerViews.ReturnType, "Count");
            _centerItem = Method(_centerViews == null ? null : _centerViews.ReturnType, "get_Item", typeof(int));
            _centerInvoke = Method(tCenterItem, "InvokeOptionSelected");

            _cmInstance = Getter(tCombat, "Instance");
            _cmIsAuto = Getter(tCombat, "IsAutoBattle");
            _cmToggleAuto = Method(tCombat, "ToggleAutoBattle");
            _panelAutoButton = Getter(TurnPanelType, "autoBattleButton");
            _panelHotkeyUsable = _panelAutoButton == null ? null : Method(TurnPanelType, "IsHotkeyUsable", _panelAutoButton.ReturnType);
            _panelClickAuto = Method(TurnPanelType, "onClickAutoBattleButton");
            _panelRefreshAuto = Method(TurnPanelType, "UpdateAutoBattleButtonText");

            _vmInstance = InheritedStaticGetter(tViews, "Instance");
            _vmTips = Method(tViews, "Tips", typeof(string));
            _vmPopup = Method(tViews, "PopupTipsDialog", typeof(string), typeof(string));

            _gameObject = Getter(tComponent, "gameObject");
            _activeInHierarchy = Getter(tGameObject, "activeInHierarchy");
            _isActiveAndEnabled = Getter(tBehaviour, "isActiveAndEnabled");
            _objAlive = tObject == null ? null : Method(tObject, "op_Implicit", tObject);
            _findObjects = FindObjectsOfType(tObject, false);
            _findObjectsAll = FindObjectsOfType(tObject, true);
            _il2cppTypeFrom = Method(typeof(Il2CppInterop.Runtime.Il2CppType), "From", typeof(Type));

            _keyDown = tKeyCode == null ? null : Method(tInput, "GetKeyDown", tKeyCode);
            _mouseButton = Method(tInput, "GetMouseButton", typeof(int));
            _mouseButtonUp = Method(tInput, "GetMouseButtonUp", typeof(int));
            _anyKeyDown = Getter(tInput, "anyKeyDown");
            _frameCount = Getter(tTime, "frameCount");
            _timeScaleGet = Getter(tTime, "timeScale");
            _timeScaleSet = Setter(tTime, "timeScale");

            if (tKeyCode != null)
            {
                KeyA = Key(tKeyCode, 97);            // KeyCode.A
                KeySpace = Key(tKeyCode, 32);        // KeyCode.Space
                _alphaKeys = new object[9][];
                _keypadKeys = new object[9][];
                for (int i = 0; i < 9; i++)
                {
                    _alphaKeys[i] = Key(tKeyCode, 49 + i);       // KeyCode.Alpha1..Alpha9
                    _keypadKeys[i] = Key(tKeyCode, 257 + i);     // KeyCode.Keypad1..Keypad9
                }
            }

            HookUsable = SceneUpdate != null && _dmInstance != null;
            bool input = _keyDown != null && _anyKeyDown != null && KeyA != null;
            NumberKeysUsable = HookUsable && input && _inputFieldFocused != null && _dmNormalOption != null &&
                               _ninoViews != null && _ninoCount != null && _ninoItem != null && _ninoInvoke != null &&
                               _gameObject != null && _activeInHierarchy != null && _isActiveAndEnabled != null && _objAlive != null;
            KeepAutoUsable = HookUsable && input && _dmRunner != null && _runnerIsRunning != null && _dmAuto != null &&
                             _dmSetAuto != null && _mouseButton != null && _mouseButtonUp != null && _frameCount != null;
            bool battle = HookUsable && input && _cmInstance != null && _objAlive != null;
            AutoBattleUsable = battle && _cmIsAuto != null && _cmToggleAuto != null && _panelAutoButton != null &&
                               _panelHotkeyUsable != null && _panelClickAuto != null && _panelRefreshAuto != null;
            BattleSpeedUsable = battle && _timeScaleGet != null && _timeScaleSet != null;
            TextSpeedUsable = HookUsable && input && _dmSetTextSpeed != null && _dmInitTextSpeed != null &&
                              _dmNormalLine != null && _lineSpeed != null && _objAlive != null;
            MessagesUsable = _vmInstance != null && _vmTips != null;
            KeyListUsable = HookUsable && input && _vmInstance != null && _vmPopup != null;
            return _problems.ToArray();
        }

        static Type FindType(string assemblyName, string typeName)
        {
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            foreach (Assembly a in loaded)
            {
                if (a.GetName().Name != assemblyName) continue;
                Type t = a.GetType(typeName, false);
                if (t != null) return t;
            }
            try
            {
                Type t = Assembly.Load(new AssemblyName(assemblyName)).GetType(typeName, false);
                if (t != null) return t;
            }
            catch (Exception) { }
            foreach (Assembly a in loaded)
            {
                Type t = null;
                try { t = a.GetType(typeName, false); } catch (Exception) { }
                if (t != null) return t;
            }
            _problems.Add("type " + typeName);
            return null;
        }

        static MethodInfo Method(Type t, string name, params Type[] args)
        {
            if (t == null) return null;         // the missing type was already reported
            MethodInfo m = null;
            try { m = t.GetMethod(name, All, null, args, null); } catch (Exception) { }
            if (m == null) _problems.Add(t.Name + "." + name);
            return m;
        }

        static MethodInfo Getter(Type t, string name)
        {
            if (t == null) return null;
            PropertyInfo p = null;
            try { p = t.GetProperty(name, All); } catch (Exception) { }
            MethodInfo m = p == null ? null : p.GetGetMethod(true);
            if (m == null) _problems.Add(t.Name + "." + name);
            return m;
        }

        static MethodInfo Setter(Type t, string name)
        {
            if (t == null) return null;
            PropertyInfo p = null;
            try { p = t.GetProperty(name, All); } catch (Exception) { }
            MethodInfo m = p == null ? null : p.GetSetMethod(true);
            if (m == null) _problems.Add(t.Name + "." + name + " (set)");
            return m;
        }

        // A static property declared on a base class (Singleton<T>.Instance)
        static MethodInfo InheritedStaticGetter(Type t, string name)
        {
            if (t == null) return null;
            for (Type cur = t; cur != null && cur != typeof(object); cur = cur.BaseType)
            {
                PropertyInfo p = null;
                try { p = cur.GetProperty(name, BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly); } catch (Exception) { }
                MethodInfo m = p == null ? null : p.GetGetMethod(true);
                if (m != null) return m;
            }
            _problems.Add(t.Name + "." + name);
            return null;
        }

        // UnityEngine.Object.FindObjectsOfType(Il2CppSystem.Type [, bool includeInactive]): the plain, non-generic ones
        static MethodInfo FindObjectsOfType(Type tObject, bool withInactiveFlag)
        {
            if (tObject == null) return null;
            foreach (MethodInfo m in tObject.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (m.Name != "FindObjectsOfType" || m.IsGenericMethod) continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length == 0 || ps[0].ParameterType.FullName != "Il2CppSystem.Type") continue;
                if (!withInactiveFlag && ps.Length == 1) return m;
                if (withInactiveFlag && ps.Length == 2 && ps[1].ParameterType == typeof(bool)) return m;
            }
            _problems.Add(withInactiveFlag ? "Object.FindObjectsOfType(Type, bool)" : "Object.FindObjectsOfType(Type)");
            return null;
        }

        static object[] Key(Type keyCode, int value)
        {
            return new object[] { Enum.ToObject(keyCode, value) };
        }

        // "F1", "B", "Tab" ... -> the argument for KeyDown, or null when there is no such key
        public static object[] ParseKey(string name)
        {
            if (_keyCodeType == null || string.IsNullOrEmpty(name)) return null;
            if (name.Length == 1 && name[0] >= '0' && name[0] <= '9') name = "Alpha" + name;
            try
            {
                object v = Enum.Parse(_keyCodeType, name, true);
                if (!Enum.IsDefined(_keyCodeType, v) || Convert.ToInt32(v) == 0) return null;
                return new object[] { v };
            }
            catch (Exception) { return null; }
        }

        // ---- calls -----------------------------------------------------------------

        static bool Bool(MethodInfo m, object target, object[] args)
        {
            return (bool)m.Invoke(target, args);
        }

        public static object DialogManager() { return _dmInstance.Invoke(null, NoArgs); }
        public static bool AutoAdvance(object dm) { return Bool(_dmAuto, dm, NoArgs); }
        public static void SetAutoAdvance(object dm, bool on) { _dmSetAuto.Invoke(dm, on ? True : False); }
        public static object NormalOptionPresenter(object dm) { return _dmNormalOption.Invoke(dm, NoArgs); }

        public static bool DialogueRunning(object dm)
        {
            if (_dmRunner == null || _runnerIsRunning == null) return true;      // unknown: do not block the number keys
            object runner = _dmRunner.Invoke(dm, NoArgs);
            return Alive(runner) && Bool(_runnerIsRunning, runner, NoArgs);
        }

        public static bool InputFieldFocused(object sceneController)
        {
            return _inputFieldFocused != null && Bool(_inputFieldFocused, sceneController, NoArgs);
        }

        public static bool AnyKeyDown() { return Bool(_anyKeyDown, null, NoArgs); }
        public static bool KeyDown(object[] key) { return Bool(_keyDown, null, key); }
        public static bool MouseHeldOrReleased() { return Bool(_mouseButton, null, Zero) || Bool(_mouseButtonUp, null, Zero); }
        public static int FrameCount() { return (int)_frameCount.Invoke(null, NoArgs); }

        public static int PressedDigit()
        {
            for (int i = 0; i < 9; i++)
            {
                if (KeyDown(_alphaKeys[i]) || KeyDown(_keypadKeys[i])) return i + 1;
            }
            return 0;
        }

        // ---- battle ----

        // The running battle, or null outside battles.
        public static object CombatManager()
        {
            object cm = _cmInstance.Invoke(null, NoArgs);
            return Alive(cm) ? cm : null;
        }

        public static bool IsAutoBattle(object cm) { return Bool(_cmIsAuto, cm, NoArgs); }
        public static void ToggleAutoBattle(object cm) { _cmToggleAuto.Invoke(cm, NoArgs); }

        // The player's turn panel of the battle screen (it holds the auto battle button).
        public static object TurnPanel()
        {
            foreach (object p in FindObjects(TurnPanelType, true))
                if (Alive(p)) return p;
            return null;
        }

        // The game's own test for its battle hot keys, applied to the auto battle button.
        public static bool AutoBattleButtonUsable(object panel)
        {
            object button = _panelAutoButton.Invoke(panel, NoArgs);
            return Alive(button) && Bool(_panelHotkeyUsable, panel, new object[] { button });
        }

        public static void ClickAutoBattleButton(object panel) { _panelClickAuto.Invoke(panel, NoArgs); }
        public static void RefreshAutoBattleButton(object panel) { _panelRefreshAuto.Invoke(panel, NoArgs); }

        public static float TimeScale() { return (float)_timeScaleGet.Invoke(null, NoArgs); }
        public static void SetTimeScale(float v) { _timeScaleSet.Invoke(null, new object[] { v }); }

        // ---- text speed ----

        // Characters per second of the normal text box, or -1 when it is not there (yet).
        public static int CurrentTextSpeed(object dm)
        {
            object line = _dmNormalLine.Invoke(dm, NoArgs);
            return Alive(line) ? (int)_lineSpeed.Invoke(line, NoArgs) : -1;
        }

        public static void SetTextSpeed(object dm, int charsPerSecond) { _dmSetTextSpeed.Invoke(dm, new object[] { charsPerSecond }); }
        public static void RestoreTextSpeed(object dm) { _dmInitTextSpeed.Invoke(dm, NoArgs); }

        // ---- messages ----

        public static void Tips(string text)
        {
            object vm = _vmInstance.Invoke(null, NoArgs);
            if (vm != null) _vmTips.Invoke(vm, new object[] { text });
        }

        public static void Popup(string text, string title)
        {
            object vm = _vmInstance.Invoke(null, NoArgs);
            if (vm != null) _vmPopup.Invoke(vm, new object[] { text, title });
        }

        // ---- unity helpers ----

        // false for null and for Unity objects that were destroyed
        public static bool Alive(object unityObject)
        {
            return unityObject != null && Bool(_objAlive, null, new object[] { unityObject });
        }

        public static bool ActiveAndEnabled(object behaviour) { return Bool(_isActiveAndEnabled, behaviour, NoArgs); }

        static bool ActiveInHierarchy(object component)
        {
            object go = _gameObject.Invoke(component, NoArgs);
            return go != null && Bool(_activeInHierarchy, go, NoArgs);
        }

        public static IntPtr PointerOf(object il2cppObject)
        {
            Il2CppObjectBase o = il2cppObject as Il2CppObjectBase;
            return o == null ? IntPtr.Zero : o.Pointer;
        }

        // The choices of one list that are on screen, in display order.
        public static List<object> ShownOptions(object presenter, bool nino)
        {
            List<object> result = new List<object>();
            MethodInfo getViews = nino ? _ninoViews : _centerViews;
            MethodInfo getCount = nino ? _ninoCount : _centerCount;
            MethodInfo getItem = nino ? _ninoItem : _centerItem;
            if (getViews == null || getCount == null || getItem == null) return result;
            object views = getViews.Invoke(presenter, NoArgs);
            if (views == null) return result;
            int count = (int)getCount.Invoke(views, NoArgs);
            for (int i = 0; i < count; i++)
            {
                object item = getItem.Invoke(views, new object[] { i });
                if (Alive(item) && ActiveInHierarchy(item)) result.Add(item);
            }
            return result;
        }

        // The number printed on a choice, or 0 when it shows none.
        public static int VisibleLabel(object ninoItem)
        {
            if (_ninoIndexText == null || _text == null) return 0;
            object t = _ninoIndexText.Invoke(ninoItem, NoArgs);
            if (!Alive(t) || !ActiveInHierarchy(t)) return 0;
            string s = _text.Invoke(t, NoArgs) as string;
            int v;
            if (s == null || !int.TryParse(s.Trim(), out v)) return 0;
            return v;
        }

        public static void InvokeOptionSelected(object item, bool nino)
        {
            if (!nino)
            {
                if (_centerInvoke != null) _centerInvoke.Invoke(item, NoArgs);
                return;
            }
            _ninoInvoke.Invoke(item, NoArgs);
            // what NinoOptionItem.OnPointerClick does after a left click
            if (_ninoIsValueCheck != null && _dmHideValueCheck != null && Bool(_ninoIsValueCheck, item, NoArgs))
            {
                object dm = DialogManager();
                if (dm != null) _dmHideValueCheck.Invoke(dm, NoArgs);
            }
        }

        // Scene objects of a game type, as instances of that type; with includeInactive also
        // the hidden ones. Empty when anything is missing.
        public static List<object> FindObjects(Type type, bool includeInactive)
        {
            List<object> result = new List<object>();
            MethodInfo find = includeInactive && _findObjectsAll != null ? _findObjectsAll : _findObjects;
            if (type == null || find == null || _il2cppTypeFrom == null) return result;
            try
            {
                object il2cppType = _il2cppTypeFrom.Invoke(null, new object[] { type });
                object[] args = find == _findObjectsAll ? new object[] { il2cppType, true } : new object[] { il2cppType };
                IEnumerable found = find.Invoke(null, args) as IEnumerable;
                if (found == null) return result;
                foreach (object o in found)
                {
                    IntPtr ptr = PointerOf(o);
                    if (ptr != IntPtr.Zero) result.Add(Activator.CreateInstance(type, new object[] { ptr }));
                }
            }
            catch (Exception)
            {
                result.Clear();
            }
            return result;
        }

        public static bool AnyActive(Type type) { return FindObjects(type, false).Count > 0; }
    }
}
