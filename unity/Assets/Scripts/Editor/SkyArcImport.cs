// Настройки импорта картинок игры (всё, что лежит в Resources/SkyArc): цвета без пересчёта гаммы — слой рисования
// работает с ними как canvas в браузере; без мип-уровней и без подгонки размера к степени двойки.
using UnityEditor;
using UnityEngine;

namespace SkyArc.EditorTools {

public sealed class SkyArcImport : AssetPostprocessor {
  public override uint GetVersion() { return 5; }   // музыка — потоком (5); сменились правила сжатия — картинки импортируются заново (4)
  // Музыка — потоком из сжатого файла (не распаковывается целиком в память при загрузке), эффекты — сразу в память.
  void OnPreprocessAudio() {
    string p = assetPath.Replace('\\', '/');
    if (p.IndexOf("/Resources/SkyArc/", System.StringComparison.Ordinal) < 0) return;
    var ai = (AudioImporter)assetImporter;
    bool music = p.IndexOf("/music/", System.StringComparison.Ordinal) >= 0;
    var s = ai.defaultSampleSettings;
    s.loadType = music ? AudioClipLoadType.Streaming : AudioClipLoadType.DecompressOnLoad;
    s.compressionFormat = AudioCompressionFormat.Vorbis; s.quality = music ? 0.6f : 0.8f;
    s.preloadAudioData = !music;
    ai.defaultSampleSettings = s;
    ai.forceToMono = false; ai.loadInBackground = music;
  }
  void OnPreprocessTexture() {
    string p = assetPath.Replace('\\', '/');
    if (p.IndexOf("/Resources/SkyArc/", System.StringComparison.Ordinal) < 0) return;
    var ti = (TextureImporter)assetImporter;
    bool font = p.IndexOf("/Fonts/", System.StringComparison.Ordinal) >= 0;
    bool atlas = p.IndexOf("/anim_", System.StringComparison.Ordinal) >= 0 || p.IndexOf("/maps/", System.StringComparison.Ordinal) >= 0 || p.IndexOf("/town/", System.StringComparison.Ordinal) >= 0 || p.IndexOf("/splash/title_", System.StringComparison.Ordinal) >= 0;
    bool small = p.IndexOf("/icons/art/", System.StringComparison.Ordinal) >= 0 || p.IndexOf("/objects/", System.StringComparison.Ordinal) >= 0, town = p.IndexOf("/town/", System.StringComparison.Ordinal) >= 0;
    ti.textureType = TextureImporterType.Default;
    ti.sRGBTexture = false;
    ti.alphaSource = TextureImporterAlphaSource.FromInput;
    ti.alphaIsTransparency = true;
    ti.npotScale = TextureImporterNPOTScale.None;
    ti.mipmapEnabled = font;
    ti.wrapMode = TextureWrapMode.Clamp;
    ti.filterMode = FilterMode.Bilinear;
    ti.isReadable = false;
    ti.maxTextureSize = 8192;
    // большие атласы анимаций и карта города — со сжатием (иначе сотни мегабайт памяти), мелкие спрайты и шрифты — без потерь
    ti.textureCompression = atlas ? TextureImporterCompression.CompressedHQ : TextureImporterCompression.Uncompressed;
    // Android: атласы боссов и врагов — ASTC 6×6, героев и жителей — 5×5 (на глаз не отличить от 4×4, а APK меньше вдвое)
    if (small) ti.SetPlatformTextureSettings(new TextureImporterPlatformSettings { name = "Android", overridden = true, maxTextureSize = 8192, format = TextureImporterFormat.ASTC_4x4, compressionQuality = 100 });   // иконки и предметы
    if (atlas) {
      bool foe = p.IndexOf("/sprites/boss_", System.StringComparison.Ordinal) >= 0 || p.IndexOf("/sprites/mob_", System.StringComparison.Ordinal) >= 0;
      ti.SetPlatformTextureSettings(new TextureImporterPlatformSettings { name = "Android", overridden = true, maxTextureSize = 8192, format = foe || town ? TextureImporterFormat.ASTC_6x6 : TextureImporterFormat.ASTC_5x5, compressionQuality = 100 });
    }
  }
}

}
