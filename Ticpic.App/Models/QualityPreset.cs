namespace Ticpic.App.Models;

public enum QualityPreset
{
    Fast,
    Balanced,
    High,
    Ultra
}

public enum EncoderKind
{
    Auto,
    Nvenc,
    Amf,
    Qsv,
    Software
}

public readonly record struct QualityProfile(
    int Fps,
    int Crf,
    string SoftwarePreset,
    int NvencCq,
    string NvencPreset,
    int? MaxWidth);

public static class QualityProfiles
{
    public static QualityProfile Get(QualityPreset preset) => preset switch
    {
        QualityPreset.Fast => new(24, 28, "ultrafast", 28, "p1", 1280),
        QualityPreset.Ultra => new(60, 16, "veryfast", 15, "p6", null),
        QualityPreset.High => new(30, 23, "ultrafast", 23, "p4", 1920),
        _ => new(30, 23, "ultrafast", 23, "p4", 1920)
    };

    public static QualityPreset Normalize(QualityPreset preset) =>
        preset == QualityPreset.High ? QualityPreset.Balanced : preset;

    public static string Title(QualityPreset preset) => preset switch
    {
        QualityPreset.Fast => "Быстро",
        QualityPreset.Ultra => "Ультра",
        _ => "Норм"
    };

    public static string Hint(QualityPreset preset) => preset switch
    {
        QualityPreset.Fast => "24 fps · лёгкий файл",
        QualityPreset.Ultra => "60 fps · макс. чёткость",
        _ => "30 fps · баланс"
    };
}
