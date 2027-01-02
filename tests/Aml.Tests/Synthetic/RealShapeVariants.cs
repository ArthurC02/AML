namespace Aml.Tests.Synthetic;

public sealed partial class SyntheticCaseGenerator
{
    public static readonly DatedRole[] DatedRoleCases =
        [DatedRole.ChildDirector, DatedRole.ChildDirector, DatedRole.ChildDirector, DatedRole.ChildDirector, DatedRole.ChildDefendant, DatedRole.ChildDefendant,
         DatedRole.ChildVictim, DatedRole.ChildVictim, DatedRole.ChildJudge, DatedRole.ChildJudge, DatedRole.AdultDirector, DatedRole.AdultDirector];

    public enum DatedRole { ChildDirector, ChildDefendant, ChildVictim, ChildJudge, AdultDirector }

    public static readonly NotesEvent[] NotesEventCases = Enum.GetValues<NotesEvent>();

    public enum NotesEvent
    {
        ChargedAtThree, ActsBeforeBirth, ConvictedAtTen,
        RelativeConviction, CompanyFounded, ReviewDate, PersonsBirth, LawByYear, ThirtyAtEvent, FifteenAtEvent, LaterEventOnly, NoDates,
    }

    public static readonly NotesBirth[] NotesBirthCases = Enum.GetValues<NotesBirth>();

    public enum NotesBirth
    {
        FarFullDate, FarYear, LabelForm, BornLater,
        OwnBirthDate, RelativeBirth, RelativeLabelLine, PronounAfterRelative, Namesake, YearTypo, FarAndNear, DifferentNamesake, FatherWithHonorific, LongerName,
    }

    public static readonly DeathOpening[] DeathOpeningCases = Enum.GetValues<DeathOpening>();

    public enum DeathOpening { DiedYearsBefore, DiedYearBefore, DiedAfterOpening, DeceasedWithoutDate, DiedOpeningYear }

    private sealed record RealShapeVariant(DatedRole? Dated = null, NotesEvent? Event = null, NotesBirth? Birth = null, DeathOpening? Death = null)
    {
        public bool Plain => this is { Dated: null, Event: null, Birth: null, Death: null };

        public string[] Tags => this switch
        {
            { Dated: { } dated } => [$"dated-role:{dated}"],
            { Event: { } notes } => [$"notes-event:{notes}"],
            { Birth: { } birth } => [$"notes-birth:{birth}"],
            { Death: { } death } => [$"death-opening:{death}"],
            _ => [],
        };

        public bool SamePerson(int i) => this switch
        {
            { Death: { } death } => death is not (DeathOpening.DiedYearsBefore or DeathOpening.DiedYearBefore),
            { Birth: { } birth } => birth is not (NotesBirth.FarFullDate or NotesBirth.FarYear or NotesBirth.LabelForm or NotesBirth.BornLater),
            { Event: { } notes } => notes is not (NotesEvent.ChargedAtThree or NotesEvent.ActsBeforeBirth or NotesEvent.ConvictedAtTen),
            { Dated: { } dated } => dated == DatedRole.AdultDirector,
            _ => i % 2 == 0,
        };
    }
}
