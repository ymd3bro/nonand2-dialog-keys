// Nonand2DialogKeys - BepInEx 6 (IL2CPP) plugin for "project_nonmp" (nonand2).
//
//   * Number keys 1-9 (top row and numpad) pick the dialogue choice with that number.
//   * Auto text advance: the game already toggles it with the A key (Space or a click
//     turns it off). The game switches it off again whenever a conversation ends; this
//     plugin switches it back on when the next conversation starts, so "auto" stays on
//     until the player turns it off.
//
// Drop the built DLL into BepInEx\plugins. No other file is needed.
//
// Everything runs from one Harmony postfix on SceneController.Update (the method in which
// the game itself reads the A / Space keys) and only calls methods the game calls itself.
//
// The game's types are reached by reflection: the C# 5 compiler that ships with Windows
// (see build.ps1) cannot read the generated interop assemblies, and reflection also lets
// the plugin switch a feature off cleanly when a game update removes something.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;

namespace Nonand2DialogKeys
{
    [BepInPlugin("nonand2.dialogkeys", "Nonand2 Dialog Keys", "1.0.0")]
    public class Plugin : BasePlugin
    {
        static ManualLogSource _log;
        static ConfigEntry<bool> _cfgNumberKeys;
        static ConfigEntry<bool> _cfgKeepAuto;

        static bool _numberKeys;
        static bool _keepAuto;
        static int _tickErrors;
        static int _selectErrors;

        // auto-advance bookkeeping
        static bool _prevAuto;
        static bool _prevRunning;
        static bool _restoreAuto;          // the game reset "auto" because a conversation ended
        static int _lastUserInputFrame = -1000;

        public override void Load()
        {
            _log = Log;
            _cfgNumberKeys = Config.Bind("General", "NumberKeySelect", true,
                "Number keys 1-9 (top row and numpad) select the dialogue choice with that number.");
            _cfgKeepAuto = Config.Bind("General", "KeepAutoAcrossConversations", true,
                "Auto advance (A key) stays on for the following conversations until you turn it off with A, Space or a click.");

            string[] problems = Game.Resolve();
            foreach (string p in problems) _log.LogWarning("Not found in this game version: " + p);

            _numberKeys = _cfgNumberKeys.Value && Game.NumberKeysUsable;
            _keepAuto = _cfgKeepAuto.Value && Game.KeepAutoUsable;
            if (!Game.HookUsable || (!_numberKeys && !_keepAuto))
            {
                _log.LogError("Nothing to do (game updated, or both features are off in the config). The plugin is inactive.");
                return;
            }
            try
            {
                MethodInfo post = typeof(Plugin).GetMethod("PostSceneUpdate", BindingFlags.Static | BindingFlags.Public);
                new Harmony("nonand2.dialogkeys").Patch(Game.SceneUpdate, null, new HarmonyMethod(post));
                _log.LogInfo("Ready. Number keys pick a choice: " + (_numberKeys ? "on" : "off") +
                             ". Keep auto advance (A key) across conversations: " + (_keepAuto ? "on" : "off") + ".");
            }
            catch (Exception e)
            {
                _log.LogError("Could not hook SceneController.Update. The plugin is inactive. " + e);
            }
        }

        public static void PostSceneUpdate(object __instance)
        {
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
            if (dm == null) return;

            if (_keepAuto) KeepAuto(dm);

            if (_numberKeys && Game.AnyKeyDown())
            {
                int n = Game.PressedDigit();
                if (n > 0 && !Game.InputFieldFocused(sceneController))
                {
                    try
                    {
                        SelectOption(dm, n);
                    }
                    catch (Exception e)
                    {
                        if (_selectErrors++ < 5) _log.LogError("Selecting choice " + n + " failed: " + e);
                    }
                }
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
            foreach (object p in Game.FindActive(Game.NinoPresenterType))
            {
                if (Game.PointerOf(p) == mainPtr) continue;
                if (TrySelect(p, n, true)) return;
            }
            foreach (object p in Game.FindActive(Game.CenterPresenterType))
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
        public static Type NinoPresenterType, CenterPresenterType, ShopViewType;
        public static object[] KeyA, KeySpace;
        static object[][] _alphaKeys, _keypadKeys;

        static MethodInfo _inputFieldFocused;
        static MethodInfo _dmInstance, _dmRunner, _dmAuto, _dmNormalOption, _dmSetAuto, _dmHideValueCheck;
        static MethodInfo _runnerIsRunning;
        static MethodInfo _ninoViews, _ninoCount, _ninoItem, _ninoIndexText, _ninoIsValueCheck, _ninoInvoke;
        static MethodInfo _centerViews, _centerCount, _centerItem, _centerInvoke;
        static MethodInfo _gameObject, _activeInHierarchy, _isActiveAndEnabled, _text, _objAlive, _findObjects, _il2cppTypeFrom;
        static MethodInfo _keyDown, _mouseButton, _mouseButtonUp, _anyKeyDown, _frameCount;

        public static bool HookUsable, NumberKeysUsable, KeepAutoUsable;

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
            Type tInput = FindType("UnityEngine.InputLegacyModule", "UnityEngine.Input");
            Type tKeyCode = FindType("UnityEngine.CoreModule", "UnityEngine.KeyCode");
            Type tTime = FindType("UnityEngine.CoreModule", "UnityEngine.Time");
            Type tObject = FindType("UnityEngine.CoreModule", "UnityEngine.Object");
            Type tComponent = FindType("UnityEngine.CoreModule", "UnityEngine.Component");
            Type tGameObject = FindType("UnityEngine.CoreModule", "UnityEngine.GameObject");
            Type tBehaviour = FindType("UnityEngine.CoreModule", "UnityEngine.Behaviour");

            SceneUpdate = Method(tScene, "Update");
            _inputFieldFocused = Method(tScene, "IsAnyInputFieldFocused");

            _dmInstance = Getter(tDm, "_instance");
            _dmRunner = Getter(tDm, "dialogueRunner");
            _dmAuto = Getter(tDm, "AutoAdvance");
            _dmNormalOption = Getter(tDm, "_normalOption");
            _dmSetAuto = Method(tDm, "SetAutoAdvance", typeof(bool));
            _dmHideValueCheck = Method(tDm, "HideValueCheckPanel");
            _runnerIsRunning = Getter(_dmRunner == null ? null : _dmRunner.ReturnType, "IsDialogueRunning");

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

            _gameObject = Getter(tComponent, "gameObject");
            _activeInHierarchy = Getter(tGameObject, "activeInHierarchy");
            _isActiveAndEnabled = Getter(tBehaviour, "isActiveAndEnabled");
            _objAlive = tObject == null ? null : Method(tObject, "op_Implicit", tObject);
            _findObjects = FindObjectsOfType(tObject);
            _il2cppTypeFrom = Method(typeof(Il2CppInterop.Runtime.Il2CppType), "From", typeof(Type));

            _keyDown = tKeyCode == null ? null : Method(tInput, "GetKeyDown", tKeyCode);
            _mouseButton = Method(tInput, "GetMouseButton", typeof(int));
            _mouseButtonUp = Method(tInput, "GetMouseButtonUp", typeof(int));
            _anyKeyDown = Getter(tInput, "anyKeyDown");
            _frameCount = Getter(tTime, "frameCount");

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

        // UnityEngine.Object.FindObjectsOfType(Il2CppSystem.Type): the plain, non-generic one
        static MethodInfo FindObjectsOfType(Type tObject)
        {
            if (tObject == null) return null;
            foreach (MethodInfo m in tObject.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (m.Name != "FindObjectsOfType" || m.IsGenericMethod) continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType.FullName == "Il2CppSystem.Type") return m;
            }
            _problems.Add("Object.FindObjectsOfType(Type)");
            return null;
        }

        static object[] Key(Type keyCode, int value)
        {
            return new object[] { Enum.ToObject(keyCode, value) };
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

        public static bool InputFieldFocused(object sceneController) { return Bool(_inputFieldFocused, sceneController, NoArgs); }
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

        // Active scene objects of a game type, as instances of that type. Empty when anything is missing.
        public static List<object> FindActive(Type type)
        {
            List<object> result = new List<object>();
            if (type == null || _findObjects == null || _il2cppTypeFrom == null) return result;
            try
            {
                object il2cppType = _il2cppTypeFrom.Invoke(null, new object[] { type });
                IEnumerable found = _findObjects.Invoke(null, new object[] { il2cppType }) as IEnumerable;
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

        public static bool AnyActive(Type type) { return FindActive(type).Count > 0; }
    }
}
