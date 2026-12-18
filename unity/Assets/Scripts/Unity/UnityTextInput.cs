// Ввод текста для окон (имя, код комнаты, адрес сервера): символы с клавиатуры компьютера за кадр и системная клавиатура телефона.
using System.Text;
using UnityEngine;
using SkyArc.Ui;

namespace SkyArc.UnityRt {

public static class UnityTextInput {
  static readonly StringBuilder typed = new StringBuilder();

  // Набранное за кадр: символы, '\b' — стереть, '\n' — ввод.
  public static string TypedChars() {
#if ENABLE_INPUT_SYSTEM && SKYARC_INPUTSYSTEM
    var kb = UnityEngine.InputSystem.Keyboard.current;
    if (kb == null) return "";
    if (kb != listening) { if (listening != null) listening.onTextInput -= OnChar; kb.onTextInput += OnChar; listening = kb; frame = Time.frameCount; typed.Clear(); }
    // символы копятся и между кадрами, когда поле не открыто: старое отбрасываем
    if (Time.frameCount - frame > 2) typed.Clear();
    frame = Time.frameCount;
    string s = typed.ToString(); typed.Clear();
    if (kb.backspaceKey.wasPressedThisFrame) s += '\b';
    if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) s += '\n';
    return s;
#else
    typed.Clear();
    foreach (char c in Input.inputString) typed.Append(c == '\r' ? '\n' : c);
    return typed.ToString();
#endif
  }
#if ENABLE_INPUT_SYSTEM && SKYARC_INPUTSYSTEM
  static UnityEngine.InputSystem.Keyboard listening;
  static int frame;
  static void OnChar(char c) { if (c >= ' ' && c != 127 && typed.Length < 256) typed.Append(c); }
#endif

  // Клавиатура телефона; null — её нет (компьютер).
  public static ITouchText Open(string text, int max, bool url) {
    if (!TouchScreenKeyboard.isSupported) return null;
    return new Touch(TouchScreenKeyboard.Open(text ?? "", url ? TouchScreenKeyboardType.URL : TouchScreenKeyboardType.Default, false, false, false, false, "", max));
  }
  sealed class Touch : ITouchText {
    readonly TouchScreenKeyboard kb;
    public Touch(TouchScreenKeyboard kb) { this.kb = kb; }
    public string Text { get { return kb.text; } }
    public bool Done { get { return kb.status != TouchScreenKeyboard.Status.Visible; } }
  }
}

}
