// Платформа Unity для ядра игры: сохранение (файл в папке данных приложения), данные (текстовые ресурсы),
// звук (запечённые эффекты веб-версии и музыка), ввод (клавиатура, мышь, касания — новая или старая система ввода).
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using SkyArc.Core;

namespace SkyArc.UnityRt {

// Сохранение: по файлу на ключ в Application.persistentDataPath (переживает обновление приложения).
public sealed class UnityStorage : IStorage {
  static string PathOf(string key) {
    var sb = new System.Text.StringBuilder();
    foreach (char c in key) sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
    return Path.Combine(Application.persistentDataPath, sb + ".json");
  }
  // Файла нет или он пуст — null. Файл есть, но не читается (занят антивирусом, сбой диска) — пробуем ещё; для сохранения
  // игры затем ошибка: «не прочиталось» нельзя принять за «сохранения нет», иначе новая игра затрёт целый прогресс.
  public string Get(string key) {
    string p = PathOf(key);
    for (int i = 0; ; i++) {
      try { if (!File.Exists(p)) return null; string s = File.ReadAllText(p, System.Text.Encoding.UTF8); return string.IsNullOrEmpty(s) ? null : s; }
      catch (Exception e) {
        if (i < 4) { System.Threading.Thread.Sleep(20); continue; }
        Debug.LogWarning("Sky Arc: не удалось прочитать " + key + ": " + e.Message);
        if (key.StartsWith(ProfileService.KEY, StringComparison.Ordinal)) throw;
        return null;
      }
    }
  }
  public void Set(string key, string value) {
    try {
      // сначала во временный файл, потом замена одним действием: сбой посреди записи не портит прежнее сохранение
      string p = PathOf(key), tmp = p + ".tmp";
      using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write)) {
        var b = System.Text.Encoding.UTF8.GetBytes(value ?? "");
        f.Write(b, 0, b.Length); f.Flush(true);
      }
      if (!File.Exists(p)) { File.Move(tmp, p); return; }
      try { File.Replace(tmp, p, null); }
      catch (Exception e) when (e is PlatformNotSupportedException || e is NotImplementedException || e is NotSupportedException) { File.Delete(p); File.Move(tmp, p); }
    } catch (Exception e) { Debug.LogWarning("Sky Arc: не удалось записать сохранение: " + e.Message); }
  }
}

// Данные игры: Resources/SkyArc/Data/<имя>.json (те же файлы, что data/*.json веб-версии).
public sealed class UnityDataSource : IDataSource {
  public string ReadText(string path) {
    string p = path.EndsWith(".json", StringComparison.Ordinal) ? path.Substring(0, path.Length - 5) : path;
    var t = Resources.Load<TextAsset>("SkyArc/Data/" + p);
    return t != null ? t.text : null;
  }
  public IEnumerable<string> ListNavMaps() {
    foreach (var t in Resources.LoadAll<TextAsset>("SkyArc/Data/nav")) yield return t.name;
  }
}

// Звук: эффекты — короткие записи синтезатора веб-версии (Resources/SkyArc/sfx), музыка — Resources/SkyArc/music.
public sealed class UnityAudio {
  readonly GameObject root;
  readonly List<AudioSource> pool = new List<AudioSource>();
  readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
  readonly Dictionary<string, float> last = new Dictionary<string, float>();
  AudioSource charge, trackA, trackB;
  string trackName;
  float vol = 0.6f, musicVol = 0.5f, fadeIn, fadeOut;
  bool suspended;

  public UnityAudio(GameObject host) {
    root = new GameObject("SkyArcAudio");
    root.transform.SetParent(host.transform, false);
    // без «ушей» сцены Unity не выводит ни звука (камеру сцены создаёт SkyArcView, и слушателя у неё нет)
    if (UnityEngine.Object.FindAnyObjectByType<AudioListener>() == null) root.AddComponent<AudioListener>();
    for (int i = 0; i < 12; i++) pool.Add(NewSource());
    charge = NewSource(); trackA = NewSource(); trackB = NewSource();
    trackA.loop = true; trackB.loop = true;
  }
  AudioSource NewSource() { var s = root.AddComponent<AudioSource>(); s.playOnAwake = false; s.spatialBlend = 0; return s; }

  public void SetVolume(float v) { vol = Mathf.Clamp01(v); }
  public void SetMusicVolume(float v) { musicVol = Mathf.Clamp01(v); if (trackA.isPlaying && fadeIn <= 0) trackA.volume = musicVol; }

  AudioClip Clip(string name) {
    AudioClip c;
    if (clips.TryGetValue(name, out c)) return c;
    c = Resources.Load<AudioClip>("SkyArc/sfx/" + name);
    clips[name] = c;
    return c;
  }
  public void Play(string name) {
    if (vol <= 0 || suspended || string.IsNullOrEmpty(name)) return;
    float now = Time.unscaledTime, t;
    if (last.TryGetValue(name, out t) && now - t < 0.045f) return;   // один и тот же звук не чаще раза в 45 мс
    last[name] = now;
    if (name == "chargeStop") { charge.Stop(); return; }
    if (name == "chargeFull") charge.Stop();
    var clip = Clip(name);
    if (clip == null) return;
    if (name == "chargeStart") { charge.clip = clip; charge.volume = vol; charge.Play(); return; }
    AudioSource free = null;
    foreach (var s in pool) if (!s.isPlaying) { free = s; break; }
    if (free == null) { if (pool.Count < 24) { free = NewSource(); pool.Add(free); } else free = pool[0]; }
    free.clip = clip; free.volume = vol; free.Play();
  }

  // Музыка: смена с плавным переходом; нет боевой темы этажа («f1b») — общая тема босса.
  public void Music(string name) {
    if (name == trackName) return;
    trackName = name;
    var old = trackA; trackA = trackB; trackB = old;   // прежняя дорожка гаснет в trackB
    fadeOut = trackB.isPlaying ? 0.7f : 0;
    trackA.Stop(); trackA.clip = null;
    if (string.IsNullOrEmpty(name)) return;
    var clip = Resources.Load<AudioClip>("SkyArc/music/" + name);
    if (clip == null && name != "boss" && name.EndsWith("b", StringComparison.Ordinal)) { trackName = "boss"; clip = Resources.Load<AudioClip>("SkyArc/music/boss"); }
    if (clip == null) return;
    trackA.clip = clip; trackA.volume = 0; fadeIn = 0.9f;
    if (!suspended) trackA.Play();
  }
  public void Update(float dt) {
    if (fadeOut > 0) {
      fadeOut -= dt;
      trackB.volume = Mathf.Max(0, trackB.volume - musicVol * dt / 0.7f);
      if (fadeOut <= 0) { trackB.Stop(); trackB.clip = null; }
    }
    if (fadeIn > 0) {
      fadeIn -= dt;
      trackA.volume = fadeIn <= 0 ? musicVol : Mathf.Min(musicVol, trackA.volume + musicVol * dt / 0.9f);
    }
  }
  public void Suspend() { suspended = true; trackA.Pause(); charge.Stop(); }
  // состояние музыки (замер скорости, проверки)
  public string Diag() { var c = trackA.clip; return "музыка " + (trackName ?? "—") + ": " + (c != null ? c.name + ", " + c.loadState + ", играет " + trackA.isPlaying + ", " + trackA.time.ToString("0.0") + " с, громкость " + trackA.volume.ToString("0.00") : "нет дорожки") + "; слушатель " + (UnityEngine.Object.FindAnyObjectByType<AudioListener>() != null); }
  public void Resume() { if (!suspended) return; suspended = false; if (trackA.clip != null) trackA.UnPause(); if (trackA.clip != null && !trackA.isPlaying) trackA.Play(); }
}

// Клавиши игры — по именам event.code браузера.
public enum GameKey {
  KeyW, KeyA, KeyS, KeyD, ArrowUp, ArrowDown, ArrowLeft, ArrowRight, Space, ShiftLeft, ShiftRight, KeyQ, KeyR, KeyF, Digit1, Digit2, KeyX, KeyE, Enter,
  KeyJ, KeyK, Escape, KeyT, F3, KeyM, KeyL, KeyP, KeyH, KeyY, Tab, Count,
}

// Касание или мышь в координатах экрана игры (слева сверху, в «точках» интерфейса).
public struct PointerInfo {
  public int Id;          // −1 — мышь
  public float X, Y;
  public bool Pressed, Held, Released;
}

public static class UnityInput {
  public static readonly List<PointerInfo> Pointers = new List<PointerInfo>();
  public static float MouseX, MouseY;
  public static bool MouseSeen;        // курсор над окном игры
  public static bool HasTouch;         // были касания — показываем экранные кнопки
  public static float Wheel;           // прокрутка колесом за кадр, в точках (вниз — плюс)
  static readonly bool[] held = new bool[(int)GameKey.Count], pressed = new bool[(int)GameKey.Count];
  // касания, начало которых мы уже видели: быстрый тап может начаться и закончиться между кадрами —
  // тогда первым приходит «отпущено», и его нужно считать и нажатием тоже
  static readonly HashSet<int> seenTouch = new HashSet<int>();
  static PointerInfo Touch(int id, float x, float y, bool began, bool held, bool ended) {
    bool pressedNow = began || (!seenTouch.Contains(id) && (held || ended));
    if (ended) seenTouch.Remove(id); else seenTouch.Add(id);
    return new PointerInfo { Id = id, X = x, Y = y, Pressed = pressedNow, Held = held || pressedNow && !ended, Released = ended };
  }

  public static bool Held(GameKey k) { return held[(int)k]; }
  public static bool Pressed(GameKey k) { return pressed[(int)k]; }

  // scale — сколько пикселей экрана в одной точке интерфейса.
  public static void Poll(float scale) {
    Pointers.Clear();
    if (scale <= 0) scale = 1;
    float H = Screen.height;
#if ENABLE_INPUT_SYSTEM && SKYARC_INPUTSYSTEM
    var kb = UnityEngine.InputSystem.Keyboard.current;
    for (int i = 0; i < (int)GameKey.Count; i++) {
      bool h = false, p = false;
      if (kb != null) { var c = kb[Map((GameKey)i)]; h = c.isPressed; p = c.wasPressedThisFrame; }
      held[i] = h; pressed[i] = p;
    }
    var ts = UnityEngine.InputSystem.Touchscreen.current;
    bool anyTouch = false;
    if (ts != null) {
      foreach (var t in ts.touches) {
        var ph = t.phase.ReadValue();
        if (ph == UnityEngine.InputSystem.TouchPhase.None) continue;
        anyTouch = true; HasTouch = true;
        Vector2 pos = t.position.ReadValue();
        Pointers.Add(Touch(t.touchId.ReadValue(), pos.x / scale, (H - pos.y) / scale, ph == UnityEngine.InputSystem.TouchPhase.Began,
          ph == UnityEngine.InputSystem.TouchPhase.Began || ph == UnityEngine.InputSystem.TouchPhase.Moved || ph == UnityEngine.InputSystem.TouchPhase.Stationary,
          ph == UnityEngine.InputSystem.TouchPhase.Ended || ph == UnityEngine.InputSystem.TouchPhase.Canceled));
      }
    }
    var ms = UnityEngine.InputSystem.Mouse.current;
    Wheel = ms != null ? -ms.scroll.ReadValue().y / 120f * 60f : 0;
    if (ms != null && !anyTouch) {
      Vector2 pos = ms.position.ReadValue();
      MouseX = pos.x / scale; MouseY = (H - pos.y) / scale;
      MouseSeen = pos.x >= 0 && pos.y >= 0 && pos.x <= Screen.width && pos.y <= H;
      var b = ms.leftButton;
      if (b.isPressed || b.wasPressedThisFrame || b.wasReleasedThisFrame) Pointers.Add(new PointerInfo { Id = -1, X = MouseX, Y = MouseY, Pressed = b.wasPressedThisFrame, Held = b.isPressed, Released = b.wasReleasedThisFrame });
    } else if (anyTouch) MouseSeen = false;
#else
    for (int i = 0; i < (int)GameKey.Count; i++) { var kc = MapLegacy((GameKey)i); held[i] = Input.GetKey(kc); pressed[i] = Input.GetKeyDown(kc); }
    bool anyTouch = Input.touchCount > 0;
    for (int i = 0; i < Input.touchCount; i++) {
      var t = Input.GetTouch(i);
      HasTouch = true;
      Pointers.Add(Touch(t.fingerId, t.position.x / scale, (H - t.position.y) / scale, t.phase == TouchPhase.Began,
        t.phase == TouchPhase.Began || t.phase == TouchPhase.Moved || t.phase == TouchPhase.Stationary,
        t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled));
    }
    Wheel = Input.mousePresent ? -Input.mouseScrollDelta.y * 60f : 0;
    if (!anyTouch && Input.mousePresent) {
      Vector3 pos = Input.mousePosition;
      MouseX = pos.x / scale; MouseY = (H - pos.y) / scale;
      MouseSeen = pos.x >= 0 && pos.y >= 0 && pos.x <= Screen.width && pos.y <= H;
      if (Input.GetMouseButton(0) || Input.GetMouseButtonDown(0) || Input.GetMouseButtonUp(0)) Pointers.Add(new PointerInfo { Id = -1, X = MouseX, Y = MouseY, Pressed = Input.GetMouseButtonDown(0), Held = Input.GetMouseButton(0), Released = Input.GetMouseButtonUp(0) });
    } else if (anyTouch) MouseSeen = false;
#endif
  }

#if ENABLE_INPUT_SYSTEM && SKYARC_INPUTSYSTEM
  static UnityEngine.InputSystem.Key Map(GameKey k) {
    switch (k) {
      case GameKey.KeyW: return UnityEngine.InputSystem.Key.W; case GameKey.KeyA: return UnityEngine.InputSystem.Key.A;
      case GameKey.KeyS: return UnityEngine.InputSystem.Key.S; case GameKey.KeyD: return UnityEngine.InputSystem.Key.D;
      case GameKey.ArrowUp: return UnityEngine.InputSystem.Key.UpArrow; case GameKey.ArrowDown: return UnityEngine.InputSystem.Key.DownArrow;
      case GameKey.ArrowLeft: return UnityEngine.InputSystem.Key.LeftArrow; case GameKey.ArrowRight: return UnityEngine.InputSystem.Key.RightArrow;
      case GameKey.Space: return UnityEngine.InputSystem.Key.Space; case GameKey.ShiftLeft: return UnityEngine.InputSystem.Key.LeftShift;
      case GameKey.ShiftRight: return UnityEngine.InputSystem.Key.RightShift; case GameKey.KeyQ: return UnityEngine.InputSystem.Key.Q;
      case GameKey.KeyR: return UnityEngine.InputSystem.Key.R; case GameKey.KeyF: return UnityEngine.InputSystem.Key.F;
      case GameKey.Digit1: return UnityEngine.InputSystem.Key.Digit1; case GameKey.Digit2: return UnityEngine.InputSystem.Key.Digit2;
      case GameKey.KeyX: return UnityEngine.InputSystem.Key.X; case GameKey.KeyE: return UnityEngine.InputSystem.Key.E;
      case GameKey.Enter: return UnityEngine.InputSystem.Key.Enter; case GameKey.KeyJ: return UnityEngine.InputSystem.Key.J;
      case GameKey.KeyK: return UnityEngine.InputSystem.Key.K; case GameKey.Escape: return UnityEngine.InputSystem.Key.Escape;
      case GameKey.KeyT: return UnityEngine.InputSystem.Key.T; case GameKey.F3: return UnityEngine.InputSystem.Key.F3;
      case GameKey.KeyM: return UnityEngine.InputSystem.Key.M; case GameKey.KeyL: return UnityEngine.InputSystem.Key.L;
      case GameKey.KeyP: return UnityEngine.InputSystem.Key.P; case GameKey.KeyH: return UnityEngine.InputSystem.Key.H;
      case GameKey.KeyY: return UnityEngine.InputSystem.Key.Y; default: return UnityEngine.InputSystem.Key.Tab;
    }
  }
#else
  static KeyCode MapLegacy(GameKey k) {
    switch (k) {
      case GameKey.KeyW: return KeyCode.W; case GameKey.KeyA: return KeyCode.A; case GameKey.KeyS: return KeyCode.S; case GameKey.KeyD: return KeyCode.D;
      case GameKey.ArrowUp: return KeyCode.UpArrow; case GameKey.ArrowDown: return KeyCode.DownArrow; case GameKey.ArrowLeft: return KeyCode.LeftArrow; case GameKey.ArrowRight: return KeyCode.RightArrow;
      case GameKey.Space: return KeyCode.Space; case GameKey.ShiftLeft: return KeyCode.LeftShift; case GameKey.ShiftRight: return KeyCode.RightShift;
      case GameKey.KeyQ: return KeyCode.Q; case GameKey.KeyR: return KeyCode.R; case GameKey.KeyF: return KeyCode.F; case GameKey.Digit1: return KeyCode.Alpha1; case GameKey.Digit2: return KeyCode.Alpha2;
      case GameKey.KeyX: return KeyCode.X; case GameKey.KeyE: return KeyCode.E; case GameKey.Enter: return KeyCode.Return; case GameKey.KeyJ: return KeyCode.J; case GameKey.KeyK: return KeyCode.K;
      case GameKey.Escape: return KeyCode.Escape; case GameKey.KeyT: return KeyCode.T; case GameKey.F3: return KeyCode.F3; case GameKey.KeyM: return KeyCode.M; case GameKey.KeyL: return KeyCode.L;
      case GameKey.KeyP: return KeyCode.P; case GameKey.KeyH: return KeyCode.H; case GameKey.KeyY: return KeyCode.Y; default: return KeyCode.Tab;
    }
  }
#endif
}

}
