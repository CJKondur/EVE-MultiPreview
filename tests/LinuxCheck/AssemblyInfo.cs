// LocalizationService's language is one static setting for the whole process, and several classes here switch it
// (S3b, S8, SharedPages walk all nine languages) while others read texts in English. Run as one, as the Windows
// test project does (TestHelpers.cs), so no test reads another's language; the suite takes about two seconds.
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]
