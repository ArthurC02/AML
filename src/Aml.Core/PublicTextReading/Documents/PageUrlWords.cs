namespace Aml.Core.PublicTextReading.Documents;

internal static class PageUrlWords
{
    internal const string NoUrl = "no URL";
    internal const string NotAbsolute = "not an absolute URL";
    internal const string NotHttp = "not http or https";
    internal const string UserInfo = "a user name or password in the URL";
    internal const string OtherPort = "a port other than 80 or 443";
    internal const string NoHostName = "a host that is no host name";

    internal static readonly string TooLong = $"over {PageUrl.MaxLength} characters";
}
