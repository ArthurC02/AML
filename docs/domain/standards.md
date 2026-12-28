# Standards: BIAN and FIBO

How the domain's concepts relate to BIAN (the banking industry's service domains and business objects) and FIBO (the financial industry's ontology), and why a term of ours is kept where it differs. This is the home of every such reference; what a term means here is in the [glossary](glossary.md), what a Context does in [contexts and boundaries](contexts-and-boundaries.md). A new domain name is checked against this table first.

The relation reads from our side: *same*, *narrower* (ours is a part of theirs), *broader* (ours holds more), *none* (the standard has no such concept in what was read).

## Concepts

`People:Person` is the class `Person` of the module `People`; the modules' paths and the releases are under [sources](#sources).

| Our term | Type in Core | FIBO | BIAN | What differs, and why ours is kept |
|---|---|---|---|---|
| Party, as the screened subject | `ScreenedSubject` | narrower: `Commons:Party` | narrower: `Party` | Theirs is any person or organization. Ours is the one party a Case compares, with the data sent for that Case |
| Natural person | `ScreenedSubject.IsEntity` false | same: `People:Person` | same: party type `Person` | A party sent without a type is read as one |
| Legal person (法人) | `ScreenedSubject.IsLegalPerson` | narrower: `Commons:LegalPerson`; nearest `Commons:LegalEntity` | narrower: party type `Organisation` | FIBO's legal person is whoever has rights and duties in law, a competent human included (`LegalPersons:LegallyCompetentNaturalPerson`). Ours excludes humans, as 法人 does in Taiwan |
| Related party | `SubjectRole.RelatedParty` | narrower: `Commons:PartyRole` | narrower: `Associations` of the Party Reference Data Directory | BIAN's is any tie between parties. Ours is only a party screened together with the customer in one Case |
| Party identification | `PartyIdentification` | broader: `People:NationalIdentificationNumber`, `People:PassportNumber`, `CorporateBodies:RegistrationIdentifier` | same: `Partyidentification`, a type and a number; ISO 20022, as BIAN annotates it: `PartyIdentificationInformation` | FIBO separates the document (`People:IdentityDocument`) from its number and has no class over both persons' and firms' numbers. We compare numbers only, and add the issuing country, without which most numbers are not comparable |
| Name and alias | `Names` of the subject and the Profile | same: `People:PersonName`, `Relations:hasAlias` | name: same, `PartyName`; alias: none | Every written form is in one list, since any may match. A *weak alias* is Wolfsberg's word (p. 14); we have no such mark |
| Profile, the listed party | `SourceProfile` | none | none | Wolfsberg: an entry of a sanctions list (section 6). The word is the list vendor's. Not BIAN's Customer Profile, which holds status flags of a bank's customer |
| List type | `ListType` | none | PEP alone: `Politicalexposuretypevalues`, foreign or domestic | PEP and RCA: the Ministry of Justice's standard, Articles 2 to 4, 6 and 7. Adverse media: Wolfsberg's negative news (FAQ 1). The set itself is the bank's |
| Case | `CaseInput`, `CaseAnalysis` | none | narrower: `RegulatoryComplianceAssessment` | BIAN's example of use is a customer passed for "regulatory watch list checks". Its Customer Case is another thing: a customer's issue, mostly with a transaction, worked to its resolution |
| Alert | `Alert` | none | none | Wolfsberg (p. 2): an alert is not itself a sign of risk, but is confirmed or discounted with more information. Ours is one for each Profile, not for each matching name |
| Screening result, disposition recommendation | `ScreeningAssessment`, `DispositionRecommendation` | narrower: `Assessments:Opinion` | narrower: `RegulatoryAssessmentResult`, a free text | HIT is stricter than Wolfsberg's *true match* (p. 14), which is agreement with the list's details: ours also needs the source condition to hold. The recommendation's values are Article 22's |
| Evidence | `Evidence` | none | none; nearest `AssessmentSupportingDocument` | Theirs is a document that supports. Ours is one comparison, for or against, that may cite documents. Wolfsberg's *identifying information* (section 6.3) is what it compares |
| Verification | `PendingVerifications` | none | same: `Verification`, "the outcome of the verification routine" | The system only lists the pending ones; BIAN's result `Notperformed` says the same |
| Source condition | `SourceCondition` | none | none | Wolfsberg asks only that a list be in scope for screening. Ours asks whether what the source says of the listed party counts |
| Legal stage, procedure event | `LegalStage`, `NewsEventType` | event: narrower than `Occurrences:Occurrence`, its type than `Occurrences:OccurrenceKind`; stage: none | none | Neither standard describes criminal procedure. Its home is [screening and sources](screening-and-sources.md) |
| Document | `DocumentRecord` | narrower: `Commons:Document`; nearest `Publishers:Publication` | narrower: `Document` | Theirs is any record, an identity document included. Ours is a public text read by its id |
| Court judgment | `JudgmentId` | narrower: `Commons:Document`; the issuer is `LegalCore:CourtOfLaw` | none | Wolfsberg counts court records among the public domain of negative news (FAQ 1) |
| Customer reference | `CaseRecord.SubjectRef` | none; nearest `ProductsAndServices:CustomerIdentifier` | nearest `CustomerReference` | FIBO's identifier names the customer within the organization, BIAN's reference points to the customer. Ours is the caller's opaque text for a customer or a related party, and must not be the customer's number |
| Case report | `CaseReport` | narrower: `Assessments:AssessmentReport` | narrower: `RegulatoryAssessmentWorkProducts` | Ours restates one revision and adds nothing |

## Contexts

BIAN cuts a bank by what each part manages; name screening has no service domain of its own among those read. FIBO has no counterpart of a Context.

| Context | BIAN service domain | What differs, and why ours is kept |
|---|---|---|
| Shared kernel | none | It holds shared values, not a banking function |
| Parties and lists | nearest Party Reference Data Directory for the party, Information Provider Operation for the list | A directory maintains party data. This Context reads what a Case sends and what a vendor supplies into forms that can be compared, and maintains no customer |
| Public text reading | none; nearest Information Provider Operation | That one brings feeds in. This one also reads persons and events out of text |
| Search | none | It finds public pages for one Case |
| Identity adjudication | none; nearest Party Lifecycle Management (`IdentityProofing`) | Proofing confirms that a customer is who they claim to be. This Context decides whether two records are one party; the customer's own claim is not in question |
| Case | narrower: Regulatory Compliance | That one covers every regulatory test of the bank. This one is name screening alone |

BIAN's assessment types name the uses a bank puts screening to: `KYCAssessment`, `PEPAssessment`, `AMLAssessment`.

## Sources

Read on 2026-12-28.

| Source | Release | Licence |
|---|---|---|
| [FIBO](https://github.com/edmcouncil/fibo/tree/master_2026Q3), EDM Council | `master_2026Q3` | MIT |
| [BIAN semantic APIs](https://github.com/bian-official/public/tree/main/release14.0.0), for the business objects | 14.0.0 | Apache 2.0 |
| [BIAN artefacts](https://github.com/bian-official/artefacts), for the service domains' roles and examples of use | uploaded 2021-10-06, no release stated | Apache 2.0 |
| [Wolfsberg Guidance on Sanctions Screening](https://wolfsberg-group.org/news/publication-of-guidance-on-sanctions-screening/) | 2019 | © The Wolfsberg Group |
| [Wolfsberg Negative News Screening FAQs](https://wolfsberg-group.org/resources/general/118) | 2022 | © The Wolfsberg Group |
| [重要政治性職務之人與其家庭成員及有密切關係之人範圍認定標準](https://law.moj.gov.tw/ENG/LawClass/LawAll.aspx?pcode=I0030048), Ministry of Justice | 2024-12-03 | a regulation |

A FIBO class is `https://spec.edmcouncil.org/fibo/ontology/` + the path + the class:

| Module | Path |
|---|---|
| `People` | `FND/AgentsAndPeople/People/` |
| `Relations` | `FND/Relations/Relations/` |
| `Assessments` | `FND/Arrangements/Assessments/` |
| `Occurrences` | `FND/DatesAndTimes/Occurrences/` |
| `LegalCore` | `FND/Law/LegalCore/` |
| `ProductsAndServices` | `FND/ProductsAndServices/ProductsAndServices/` |
| `LegalPersons` | `BE/LegalEntities/LegalPersons/` |
| `CorporateBodies` | `BE/LegalEntities/CorporateBodies/` |
| `Publishers` | `BE/FunctionalEntities/Publishers/` |

`Commons` is the OMG Commons ontology FIBO now builds on: `https://www.omg.org/spec/Commons/` + `PartiesAndSituations/` (Party, PartyRole), `Organizations/` (LegalPerson, LegalEntity) or `Documents/` (Document).

Not found, and so not relied on:

- The Commons definitions: OMG's site refuses the request. What is said of those classes is from FIBO's own earlier definitions (`master_2023Q3` for Document, `master_2023Q4` for the others), which Commons has replaced and may have changed.
- BIAN's Service Landscape 14 portal: it asks for personal details first.
- The FATF glossary: its site refuses the request, so no FATF definition is given here.
