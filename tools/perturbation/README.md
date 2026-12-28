# Case perturbation measurement

From the repository root, run by hand after changing the Case flow. Use Python 3.10+ and .NET 10 with the test project's packages already cached. Allow several minutes.

    python tools/perturbation/run.py C:/tmp/aml-measure-01

Choose a new output directory outside the checkout. The command builds a private copy of the test host there. Only that build imports Measure.targets. Each simulated outage starts on fresh hosts so a cached reading cannot answer for an unavailable reader. Six fixed lanes submit invented files to the bank API and read the final revision and workbook. The platform runs in process, search and pages are stubbed, and the language model is a loopback listener with scripted answers. No external service, trained weights or Python packages are required. The two platform outages deliberately allow up to 60 seconds each before taking a snapshot of the unfinished Case.

## Reading the output

- Compare summary.json across runs. The eight centres are separate from the 108 spelling or formatting changes and 174 informative variants. A change compares the identity decisions with the centre. A decision miss compares them with the allowed answers written in advance. In particular, ten variants using unsupported date or gender spellings should change the decision to REVIEW. Report changes are still counted for these inputs.
- For an invariant variant, count each changed question once, even across repeated answers. Compare column C by question in column A, ignoring generated Case and Profile numbers and the HTTP scheme. Check changes outside the allowed list, required or forbidden text and variants expected to affect the report. A report discrepancy alone does not count as a decision miss.
- The situations check identity, pair result, condition, stage and workflow where specified. S001 through S101 come from the original generator. S102 checks an unknown gender designation against the explicit conflict in S003. Page or search person expectations requiring a trained reader are flagged in advance and reported separately in needs-model.json. Their offline outputs do not validate the trained reader.
- Inspect misses.json by set, id and factor, and changed.json for decision transitions. Wrong conclusions count a MATCH for a known different person or a NO_MATCH for a known same person. Use primary-profile truth when supplied and the explicit opposite decision for individual profiles. The two sets reuse ids. The factors check the supplied list profiles, not the identity of extra judgment results.
- times.json reports median and nearest-rank p95 in milliseconds for creation and workbook download, including cold starts. These are local test-host timings. Compare counts independently of times.

A failed build or incomplete run stops the command. See build.log and each set's run.log. Expectation misses are measurement results and do not fail the command. The output includes synthetic files, workbooks and the private build. Keep it outside Git.
