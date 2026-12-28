namespace Aml.MatchEval;

internal static partial class WorldOrdinary
{
    private sealed partial class Scenario
    {
        private void VaryDate()
        {
            switch (kind)
            {
                case "roc-conversion":
                    bank = bank with { Dobs = person.Dobs };
                    profile = profile with { Dobs = [Date(born.AddYears(-11))] };
                    break;
                case "day-month-swap":
                    int d = born.Day % 12 + 1;
                    if (d == born.Month) d = d % 12 + 1;
                    bank = bank with { Dobs = [Date(new DateOnly(born.Year, born.Month, d))] };
                    profile = profile with { Dobs = [Date(new DateOnly(born.Year, d, born.Month))] };
                    break;
                default: throw new InvalidDataException("Unknown ordinary scenario.");
            }
        }

        private void VaryBirth()
        {
            switch (kind)
            {
                case "birth-digit":
                    bank = bank with { Dobs = person.Dobs };
                    var erroneousDay = born.Day switch { 1 or 10 => born.Day + 1, 20 or 30 => born.Day - 10, _ => born.Day - 1 };
                    profile = profile with { Dobs = [Date(new DateOnly(born.Year, born.Month, erroneousDay))] };
                    break;
                case "birth-year-only":
                    bank = bank with { Dobs = person.Dobs };
                    profile = profile with { Dobs = [person.Dobs[0][..4]] };
                    break;
                default: throw new InvalidDataException("Unknown ordinary scenario.");
            }
        }

        private void RenewPassport()
        {
            bank = Passport(bank, rng, name.Country);
            profile = Passport(profile, rng, name.Country);
            if (profile.DocNumber == bank.DocNumber)
            {
                string replacementNumber = ChangeLast(bank.DocNumber!);
                profile = profile with { DocNumber = replacementNumber };
            }
        }

        private void ChangeCheckDigit()
        {
            var id = NationalId(rng, person.Gender == "Female");
            bank = bank with { DocType = "National ID", DocCountry = "Taiwan", DocNumber = id };
            profile = profile with
            {
                DocType = "National ID",
                DocCountry = "Taiwan",
                DocNumber = ChangeLast(id),
            };
        }

        private void ChangeDocumentType()
        {
            bank = bank with
            {
                DocType = name.Country == "Taiwan" ? "National ID" : "Resident Certificate",
                DocCountry = "Taiwan",
                DocNumber = name.Country == "Taiwan" ? NationalId(rng, person.Gender == "Female") : ResidentId(rng, person.Gender == "Female")
            };
            profile = Passport(profile, rng, name.Country);
        }

        private void VaryResidence()
        {
            switch (kind)
            {
                case "nationality-change":
                    bank = bank with { Countries = [extra] };
                    profile = profile with { Countries = [name.Country] };
                    break;
                case "dual-nationality":
                    bank = bank with { Countries = [name.Country] };
                    profile = profile with { Countries = Two(name.Country, extra) };
                    break;
                case "gender-missing":
                    bank = bank with { Gender = null };
                    profile = profile with { Gender = person.Gender };
                    break;
                case "address-move":
                    bank = bank with { Address = person.Address };
                    profile = profile with { Address = other.Address == person.Address ? other.Address + "之二" : other.Address };
                    break;
                default: throw new InvalidDataException("Unknown ordinary scenario.");
            }
        }
    }
}
