// Связь слоя рисования с Unity: поверхности — RenderTexture, картинки — текстуры из Resources/SkyArc.
// Путь картинки в данных игры «assets/sprites/hero_cat/down.png» → ресурс «SkyArc/sprites/hero_cat/down».
using System.Collections.Generic;
using UnityEngine;
using SkyArc.Gfx;

namespace SkyArc.UnityRt {

public static class UnityHost {
  static readonly Dictionary<string, UnityImage> images = new Dictionary<string, UnityImage>();

  public static void InstallGfx() {
    GfxHost.NewSurface = (w, h) => new UnitySurface(w, h);
    GfxHost.LoadImage = LoadImage;
  }

  public static string ResPath(string src) {
    int q = src.IndexOf('?');
    if (q >= 0) src = src.Substring(0, q);
    src = src.Replace('\\', '/');
    if (src.StartsWith("assets/", System.StringComparison.Ordinal)) src = src.Substring(7);
    int dot = src.LastIndexOf('.'), slash = src.LastIndexOf('/');
    if (dot > slash) src = src.Substring(0, dot);
    return "SkyArc/" + src;
  }

  public static IImage LoadImage(string src) {
    if (string.IsNullOrEmpty(src)) return null;
    UnityImage im;
    if (images.TryGetValue(src, out im)) return im;
    var tex = Resources.Load<Texture2D>(ResPath(src));
    im = tex != null ? new UnityImage(tex, src) : null;
    if (tex != null) tex.wrapMode = TextureWrapMode.Clamp;
    images[src] = im;
    return im;
  }

  // Фоновая подгрузка: пока игрок на заставке, картинки грузятся асинхронно (Resources.LoadAsync, по 8 сразу) —
  // в лобби и на уровне они уже в кэше, а не грузятся посреди кадра (рывки при входе). Уже загруженные пропускаются.
  public static System.Collections.IEnumerator Warm(List<string> list) {
    var batch = new List<KeyValuePair<string, ResourceRequest>>(8);
    for (int i = 0; i < list.Count || batch.Count > 0;) {
      while (batch.Count < 8 && i < list.Count) {
        string src = list[i++];
        if (string.IsNullOrEmpty(src) || images.ContainsKey(src)) continue;
        batch.Add(new KeyValuePair<string, ResourceRequest>(src, Resources.LoadAsync<Texture2D>(ResPath(src))));
      }
      if (batch.Count == 0) break;
      yield return batch[0].Value;
      for (int k = batch.Count - 1; k >= 0; k--) {
        var b = batch[k];
        if (!b.Value.isDone) continue;
        batch.RemoveAt(k);
        if (images.ContainsKey(b.Key)) continue;   // успели загрузить обычным путём
        var tex = b.Value.asset as Texture2D;
        if (tex != null) tex.wrapMode = TextureWrapMode.Clamp;
        images[b.Key] = tex != null ? new UnityImage(tex, b.Key) : null;
      }
    }
  }

  // Выгрузить картинку из памяти (большие атласы анимаций, которые не нужны в новой сцене).
  public static void Release(string src) {
    UnityImage im;
    if (!images.TryGetValue(src, out im)) return;
    images.Remove(src);
    if (im != null && im.Tex != null) Resources.UnloadAsset(im.Tex);
  }
}

}
