using Aml.Core.PublicTextReading.ProcedureEvents;

internal sealed partial class ContextProbe
{
    internal static void SelfTest()
    {
        if (Controls("甲方遭逮捕", "甲方").Single() != (NewsEventType.Arrest, "甲方遭") ||
            Controls("甲方稱甲方遭逮捕", "甲方").Any() || Controls("查扣", "查扣").Any() ||
            Controls("甲方交保後交保", "甲方").Any() || Controlled(0.4f, 1, 1) || Controlled(0, 1, 0) || Controlled(0, 0, 1) || !Controlled(0, 0.4f, 0.4f) ||
            InScope("甲方到案", ["甲方"]) || !InScope("甲方等人到案", ["甲方"]) || !InScope("到案", ["甲方"]) ||
            Nearest(["aa1", "x", "aa2"], "aa", "x") != "aa1" || Nearest(["aa", "x", "x"], "aa", "x") != null)
            throw new InvalidDataException();
    }
}
