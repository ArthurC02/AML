using System.ComponentModel;
using Aml.Core.SharedKernel;

namespace Aml.Core.PublicTextReading.Identifiers;

public sealed record NewsIdentifier(
    [property: Description("GENDER（性別）、AGE（年齡）、BIRTH_DATE（出生日期或年次）、ID_NUMBER（身分證字號，已遮罩）、NATIONALITY（國籍）、RESIDENCE（住居地或籍貫）、OCCUPATION（職業或職稱）、EMPLOYER（任職機構）")] NewsIdentifierKind Kind,
    [property: Description("報導原文；身分證字號時為 null，見 number")][property: Sensitivity(Sensitivity.Personal)] string? Text,
    [property: Description("身分證字號，已遮罩；其他種類時為 null")][property: Sensitivity(Sensitivity.Identifier)] string? Number = null);
