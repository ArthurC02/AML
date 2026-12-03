# Measure identity on official public lists

```powershell
dotnet run -c Release --project tools/Aml.MatchEval -- opendata source=ofac out=<report-dir>
dotnet run -c Release --project tools/Aml.MatchEval -- opendata source=tw-moda out=<report-dir>
dotnet run -c Release --project tools/Aml.MatchEval -- opendata source=tw-cec out=<report-dir>
```

Each run indexes the published individuals and shuffles them with `seed=20261202` by default. Up to `targets=100` profiles supply the trials. Increase this number for a larger sample. Repeatability requires the same file hash and arguments. The JSON contains aggregate measurements. The console also prints elapsed time and a receipt for the temporary directory.

| Source | Publisher and file | Rights and interpretation |
|---|---|---|
| `ofac` | US Treasury Office of Foreign Assets Control, [SDN XML](https://sanctionslistservice.ofac.treas.gov/api/PublicationPreview/exports/SDN.XML), [Sanctions List Service](https://ofac.treasury.gov/sanctions-list-service) | US federal government work, public domain under US copyright law. Measures `Individual` entries. Publication date comes from the XML. [17 USC §105](https://www.govinfo.gov/link/uscode/17/105) |
| `tw-moda` | Taiwan Ministry of Digital Affairs, Open Data Advisory Group, [official JSON file](https://www-api.moda.gov.tw/OpenData/Files/9313) and [dataset 162092](https://data.gov.tw/dataset/162092) | Taiwan Open Government Data License 1.0. Measures members of the most recent numbered term to avoid counting renewals across years. Membership supplies name observations only and carries no implication about sanctions, risk or PEP status. The reported publication date is the catalogue's initial dataset publication date. The SHA-256 identifies the actual roster file. [Licence](https://data.gov.tw/license) |
| `tw-cec` | Taiwan Central Election Commission, 2022 village-chief candidates, [election database](https://data.gov.tw/dataset/13119) | Taiwan Open Government Data License 1.0. A candidacy establishes roster membership only. Designated constructed trials have identity labels; incidental candidates may have unknown identity. [Licence](https://data.gov.tw/license) |

The UN Security Council publishes machine-readable XML. The published site terms restrict reuse to personal, noncommercial use and exclude derivative works. We found no dataset-specific permission for this benchmark's derived customer records. A UN source would require a suitable grant. [Consolidated List](https://main.un.org/securitycouncil/en/content/un-sc-consolidated-list) · [UN terms](https://www.un.org/en/about-us/terms-of-use/)

### What the rows measure

- Build one index of the full list for named perturbations and constructed negatives. For the held-out-name test, build a second index with each multi-name profile's first name removed and query that name. The ordinary alias-only perturbation in the full index tests a name that is present.
- Same-person customers carry the tested name and available gender, first interpretable birth date, citizenship and first passport of the source profile. Nationality uses the product's country reader. Birth dates retain day, month or year precision. Approximate dates, ranges and unrecognised text are omitted. The official roster in `tw-moda` supplies one name per membership; it supplies neither aliases nor usable birth dates and citizenship for the mixed-record test.
- A mixed-record negative combines the target's name with a different listed person's birth date and nationality, with no document or gender copied. A second negative constructs a surname-sharing customer with a new given name drawn from the tool's invented name components. Negative truth describes a constructed pair and makes no claim about a real customer.
- The `found` rate asks whether the intended profile appeared in the product's Case candidate routes. A matching passport can retrieve the target despite a misspelled name. `searchTop10Found` tests names alone. Each row includes candidate counts and its denominator. A perturbation that cannot be constructed from the published fields contributes no trials.
- `targetPairs` measures the product's identification of each designated pair, including retrieval misses, by passing that pair to the normal Case analyser. `retrievedTargetPairs` measures the same decisions restricted to targets returned by the Case candidate routes. Other results have no constructed identity truth and count toward candidate burden only. The measured-only identity score supplies one AUC; the three ordered decision levels supply the other.

### Files and limits

The tool downloads into a unique child of the OS temporary directory. `work=<existing-dir>` selects another parent outside a checkout and outside the report directory. Each HTTPS download has a three-minute deadline and a 64 MiB limit enforced while reading for OFAC and MODA. CEC allows a 160 MiB ZIP and an 8 MiB candidate CSV, streams the CSV directly from the archive, and rejects `keep`. OFAC's authenticated storage redirect is restricted to the publisher's observed distribution host. XML disallows DTDs and external resolution. The Taiwan JSON contains data only; the tool reads catalogue metadata from a fixed second endpoint for attribution.

The download directory and its files are removed after measurement, failure or Ctrl+C. For OFAC and MODA, `keep` retains a successful download and prints its location. The SHA-256 covers the list file alone. The cleanup byte count includes downloaded catalogue metadata when applicable.
