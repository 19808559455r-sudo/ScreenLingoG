using ScreenLingoG.Core;

namespace ScreenLingoG.App.Services;

public sealed class TranslationHistoryDocument
{
    public List<TranslationHistoryEntry> Entries { get; set; } = [];
}

public sealed class InputHistoryDocument
{
    public List<InputHistoryEntry> Entries { get; set; } = [];
}

public sealed class TestCaseDocument
{
    public List<TestCaseEntry> Entries { get; set; } = [];
}

public sealed class HistoryService
{
    private readonly JsonFileStore<TranslationHistoryDocument> translationStore;
    private readonly JsonFileStore<InputHistoryDocument> inputStore;
    private readonly JsonFileStore<TestCaseDocument> testCaseStore;
    private readonly object gate = new();
    private TranslationHistoryDocument translationDocument;
    private InputHistoryDocument inputDocument;
    private TestCaseDocument testCaseDocument;
    private readonly AppSettings settings;

    public HistoryService(AppSettings settings)
    {
        this.settings = settings;
        translationStore = new JsonFileStore<TranslationHistoryDocument>(AppPaths.HistoryPath);
        inputStore = new JsonFileStore<InputHistoryDocument>(Path.Combine(AppPaths.DataDirectory, "input-history.json"));
        testCaseStore = new JsonFileStore<TestCaseDocument>(AppPaths.TestCasesPath);
        translationDocument = translationStore.Load();
        inputDocument = inputStore.Load();
        testCaseDocument = testCaseStore.Load();
    }

    public event EventHandler? Changed;

    public IReadOnlyList<TranslationHistoryEntry> TranslationHistory
    {
        get { lock (gate) { return translationDocument.Entries.ToArray(); } }
    }

    public IReadOnlyList<InputHistoryEntry> InputHistory
    {
        get { lock (gate) { return inputDocument.Entries.ToArray(); } }
    }

    public IReadOnlyList<TestCaseEntry> TestCases
    {
        get { lock (gate) { return testCaseDocument.Entries.ToArray(); } }
    }

    public void AddTranslation(TranslationHistoryEntry entry)
    {
        if (!settings.SaveHistory)
        {
            return;
        }

        lock (gate)
        {
            translationDocument.Entries.Insert(0, entry);
            Trim(translationDocument.Entries, settings.HistoryLimit);
            translationStore.Save(translationDocument);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void AddInput(InputHistoryEntry entry)
    {
        if (!settings.SaveHistory)
        {
            return;
        }

        lock (gate)
        {
            inputDocument.Entries.Insert(0, entry);
            Trim(inputDocument.Entries, settings.HistoryLimit);
            inputStore.Save(inputDocument);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ClearTranslationHistory()
    {
        lock (gate)
        {
            translationDocument.Entries.Clear();
            translationStore.Save(translationDocument);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ClearInputHistory()
    {
        lock (gate)
        {
            inputDocument.Entries.Clear();
            inputStore.Save(inputDocument);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void AddTestCase(TestCaseEntry entry)
    {
        lock (gate)
        {
            testCaseDocument.Entries.Add(entry);
            testCaseStore.Save(testCaseDocument);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void RemoveTestCase(string id)
    {
        lock (gate)
        {
            testCaseDocument.Entries.RemoveAll(e => e.Id == id);
            testCaseStore.Save(testCaseDocument);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ClearTestCases()
    {
        lock (gate)
        {
            testCaseDocument.Entries.Clear();
            testCaseStore.Save(testCaseDocument);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static void Trim<T>(List<T> list, int limit)
    {
        if (list.Count > limit)
        {
            list.RemoveRange(limit, list.Count - limit);
        }
    }
}
