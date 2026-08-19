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

public static class EncoderCommand
{
    public static string Video(EncoderKind encoder, QualityProfile q) => encoder switch
    {
        EncoderKind.Nvenc => $"-c:v h264_nvenc -preset {q.NvencPreset} -tune ll -rc constqp -qp {q.NvencCq} -b:v 0 -rc-lookahead 0",
        EncoderKind.Amf => $"-c:v h264_amf -usage ultralowlatency -quality {AmfQuality(q)} -rc cqp -qp_i {q.NvencCq} -qp_p {q.NvencCq + 2}",
        EncoderKind.Qsv => $"-c:v h264_qsv -preset veryfast -global_quality {Math.Clamp(q.Crf - 4, 16, 30)} -look_ahead 0",
        _ => $"-c:v libx264 -preset {q.SoftwarePreset} -tune zerolatency -crf {q.Crf} -g {q.Fps}"
    };

    private static string AmfQuality(QualityProfile q) => q.Fps >= 60 ? "speed" : q.Crf >= 26 ? "speed" : "balanced";
}
