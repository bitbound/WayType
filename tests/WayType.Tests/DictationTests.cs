using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;
using WayType.Libraries.Core.Audio;
using WayType.Libraries.Core.CustomDictionary;
using WayType.Libraries.Core.Dictation;
using WayType.Libraries.Core.History;
using WayType.Libraries.Core.Prompts;
using WayType.Libraries.Core.Settings;
using WayType.Libraries.Core.Speech;
using WayType.Libraries.Core.SpeechCommands;

namespace WayType.Tests;

public class DictationCoordinatorTests
{
    private readonly InMemoryFileStore _fileStore = new();
    private readonly GatedAudioRecorder _recorder = new();
    private readonly RecordingStore _recordings;
    private readonly FakeSpeechToTextClient _speechToText = new();
    private readonly FakeTextGenerationClient _textGeneration = new();
    private readonly FakeTextInputInjector _injector = new();
    private readonly CustomDictionaryService _dictionary;
    private readonly SpeechCommandService _speechCommands;
    private readonly SettingsService _settings;
    private readonly HistoryService _history;
    private readonly DictationCoordinator _coordinator;

    public DictationCoordinatorTests()
    {
        _settings = TestSettings.Create(_fileStore, TestSettings.ConfiguredSst());
        _recordings = new RecordingStore(new TestPlatformPaths(), _fileStore);
        _dictionary = new CustomDictionaryService(new TestPlatformPaths(), _fileStore);
        _speechCommands = new SpeechCommandService(new TestPlatformPaths(), _fileStore, _settings);
        _history = new HistoryService(new TestPlatformPaths(), _fileStore, _recordings, _settings);
        _coordinator = Create(settings: _settings);
    }

    [Fact]
    public async Task StartAsync_WhenSpeechToTextIsNotConfigured_SetsErrorState()
    {
        var coordinator = Create(TestSettings.Create(new InMemoryFileStore()));
        var ct = TestContext.Current.CancellationToken;

        await coordinator.StartAsync(ct);

        Assert.Equal(DictationState.Error, coordinator.State);
        Assert.Contains("Settings", coordinator.LastError);
        Assert.Equal(0, _recorder.CallCount);
    }

    [Fact]
    public async Task StartAsync_WhenModelSelectionIsDisabledAndOnlyTheEndpointIsSet_StartsListening()
    {
        var appSettings = TestSettings.ConfiguredSst();
        appSettings.SpeechToText.ModelId = null;
        appSettings.SpeechToText.ModelSelectionEnabled = false;

        var coordinator = Create(TestSettings.Create(new InMemoryFileStore(), appSettings));
        var ct = TestContext.Current.CancellationToken;

        await coordinator.StartAsync(ct);
        Assert.True(coordinator.IsListening);

        await coordinator.StopAsync(ct);
    }

    [Fact]
    public async Task StopAsync_WithoutPostProcessing_TypesTranscriptionAndRecordsHistory()
    {
        var ct = TestContext.Current.CancellationToken;

        await _coordinator.StartAsync(ct);
        Assert.True(_coordinator.IsListening);

        await _coordinator.StopAsync(ct);

        Assert.Equal(DictationState.Idle, _coordinator.State);
        Assert.Equal(["hello there"], _injector.Typed);
        Assert.Single(_speechToText.Received);

        var entry = Assert.Single(_history.GetAll());
        Assert.Equal("hello there", entry.Text);
        Assert.Null(entry.Transcription);
        Assert.Null(entry.PromptTitle);
        Assert.Equal("whisper-1", entry.ModelId);
    }

    [Fact]
    public async Task StartAsync_WhenTheRecordingHitsTheLimit_ReportsTheTakeAsTruncated()
    {
        var ct = TestContext.Current.CancellationToken;
        var reached = new TaskCompletionSource<DictationLimitReachedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);

        _settings.Current.MaximumRecordingSeconds = 1;
        _coordinator.RecordingLimitReached += (_, args) => reached.TrySetResult(args);

        await _coordinator.StartAsync(ct);

        var args = await reached.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        await WaitUntilIdleAsync(ct);

        Assert.Equal(TimeSpan.FromSeconds(1), args.Limit);
        Assert.Equal(["hello there"], _injector.Typed);
    }

    [Fact]
    public async Task StopAsync_WhenTheUserEndsTheTake_ReportsNoTruncation()
    {
        var ct = TestContext.Current.CancellationToken;
        var truncated = false;

        _coordinator.RecordingLimitReached += (_, _) => truncated = true;

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.False(truncated);
    }

    [Fact]
    public async Task StopAsync_WithPostProcessing_TypesModelOutputAndKeepsTheRawTranscription()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.PostProcessing.Enabled = true;
        _settings.Current.PostProcessing.Endpoint = "https://text.example.test/v1";
        _settings.Current.PostProcessing.ModelId = "qwen3";

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.Equal(["cleaned up"], _injector.Typed);
        Assert.Contains("hello there", Assert.Single(_textGeneration.Prompts).User);

        var entry = Assert.Single(_history.GetAll());
        Assert.Equal("cleaned up", entry.Text);
        Assert.Equal("hello there", entry.Transcription);
        Assert.NotNull(entry.PromptTitle);
    }

    [Fact]
    public async Task StopAsync_WhenPostProcessingTimesOut_TypesTheRawTranscriptionInstead()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.PostProcessing.Enabled = true;
        _settings.Current.PostProcessing.Endpoint = "https://text.example.test/v1";
        _settings.Current.PostProcessing.ModelId = "qwen3";
        _textGeneration.Throw = new AiEndpointException("The endpoint timed out.", isTimeout: true);

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.Equal(DictationState.Idle, _coordinator.State);
        Assert.Equal(["hello there"], _injector.Typed);

        var entry = Assert.Single(_history.GetAll());
        Assert.Equal("hello there", entry.Text);
        Assert.Null(entry.Transcription);
        Assert.Null(entry.PromptTitle);
    }

    [Fact]
    public async Task StopAsync_WhenPostProcessingCannotBeReached_TypesTheRawTranscriptionAndReportsTheSkip()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.PostProcessing.Enabled = true;
        _settings.Current.PostProcessing.Endpoint = "https://text.example.test/v1";
        _settings.Current.PostProcessing.ModelId = "qwen3";
        _textGeneration.Throw = new AiEndpointException(
            "Could not reach the AI endpoint at https://text.example.test/v1/chat/completions.",
            statusCode: 400);

        PostProcessingFailedEventArgs? reported = null;
        _coordinator.PostProcessingFailed += (_, args) => reported = args;

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.Equal(DictationState.Idle, _coordinator.State);
        Assert.Null(_coordinator.LastError);
        Assert.Equal(["hello there"], _injector.Typed);
        Assert.NotNull(reported);
        Assert.Equal("Could not reach the AI endpoint at https://text.example.test/v1/chat/completions.", reported.Reason);

        var entry = Assert.Single(_history.GetAll());
        Assert.Equal("hello there", entry.Text);
        Assert.Null(entry.Transcription);
        Assert.Null(entry.PromptTitle);
    }

    [Fact]
    public async Task StopAsync_WhenPostProcessingThrowsAnythingButCancellation_StillTypesTheRawTranscription()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.PostProcessing.Enabled = true;
        _settings.Current.PostProcessing.Endpoint = "https://text.example.test/v1";
        _settings.Current.PostProcessing.ModelId = "qwen3";
        _textGeneration.Throw = new InvalidOperationException("The response was not a completion.");

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.Equal(DictationState.Idle, _coordinator.State);
        Assert.Equal(["hello there"], _injector.Typed);
    }

    [Fact]
    public async Task StopAsync_WhenPostProcessingFailsWithABody_ReportsASingleLineReason()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.PostProcessing.Enabled = true;
        _settings.Current.PostProcessing.Endpoint = "https://text.example.test/v1";
        _settings.Current.PostProcessing.ModelId = "qwen3";

        var failure = new AiEndpointException(
            "The AI endpoint at https://text.example.test/v1 returned status 500.",
            statusCode: 500,
            detail: "{\n  \"error\": \"" + new string('x', 400) + "\"\n}");
        _textGeneration.Throw = failure;

        PostProcessingFailedEventArgs? reported = null;
        _coordinator.PostProcessingFailed += (_, args) => reported = args;

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.NotNull(reported);
        Assert.DoesNotContain("\n", reported.Reason);
        Assert.DoesNotContain("\r", reported.Reason);
        Assert.EndsWith("...", reported.Reason);
        Assert.Equal(163, reported.Reason.Length);
        Assert.True(reported.Reason.Length < failure.Message.Length);
    }

    [Fact]
    public async Task StopAsync_WhenPostProcessingThrowsAProgrammingFault_LogsAnError()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.PostProcessing.Enabled = true;
        _settings.Current.PostProcessing.Endpoint = "https://text.example.test/v1";
        _settings.Current.PostProcessing.ModelId = "qwen3";
        _textGeneration.Throw = new InvalidOperationException("The response was not a completion.");

        var logger = new RecordingLogger();
        var coordinator = Create(_settings, logger);

        await coordinator.StartAsync(ct);
        await coordinator.StopAsync(ct);

        Assert.Contains(LogLevel.Error, logger.Levels);
    }

    [Fact]
    public async Task StopAsync_WhenPostProcessingCannotBeReached_LogsAWarningNotAnError()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.PostProcessing.Enabled = true;
        _settings.Current.PostProcessing.Endpoint = "https://text.example.test/v1";
        _settings.Current.PostProcessing.ModelId = "qwen3";
        _textGeneration.Throw = new AiEndpointException("The endpoint returned status 500.", statusCode: 500);

        var logger = new RecordingLogger();
        var coordinator = Create(_settings, logger);

        await coordinator.StartAsync(ct);
        await coordinator.StopAsync(ct);

        Assert.DoesNotContain(LogLevel.Error, logger.Levels);
        Assert.Contains(LogLevel.Warning, logger.Levels);
    }

    [Fact]
    public async Task StopAsync_WhenPostProcessingFails_ReportsTheSkipBeforeTyping()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.PostProcessing.Enabled = true;
        _settings.Current.PostProcessing.Endpoint = "https://text.example.test/v1";
        _settings.Current.PostProcessing.ModelId = "qwen3";
        _textGeneration.Throw = new AiEndpointException("The endpoint returned status 500.", statusCode: 500);

        var typedAtReport = -1;
        _coordinator.PostProcessingFailed += (_, _) => typedAtReport = _injector.Typed.Count;

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.Equal(0, typedAtReport);
        Assert.Equal(["hello there"], _injector.Typed);
    }

    [Fact]
    public async Task StopAsync_WhenPostProcessingFailsNearASurrogatePair_ReportsAWholeCharacterReason()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.PostProcessing.Enabled = true;
        _settings.Current.PostProcessing.Endpoint = "https://text.example.test/v1";
        _settings.Current.PostProcessing.ModelId = "qwen3";

        // 90 filler units puts the lead half of the pair exactly on the last unit the cap keeps, so
        // the guard drops it and the reason is 162 units. Any other count reaches no boundary.
        _textGeneration.Throw = new AiEndpointException(
            "The AI endpoint at https://text.example.test/v1 returned status 500.",
            statusCode: 500,
            detail: new string('x', 90) + "\U0001F600tail");

        PostProcessingFailedEventArgs? reported = null;
        _coordinator.PostProcessingFailed += (_, args) => reported = args;

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.NotNull(reported);
        Assert.Equal(162, reported.Reason.Length);
        Assert.False(char.IsHighSurrogate(reported.Reason[^4]));
    }

    [Fact]
    public async Task StopAsync_WhenPostProcessingFailsWithASecondLineBreak_ReportsASingleLineReason()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.PostProcessing.Enabled = true;
        _settings.Current.PostProcessing.Endpoint = "https://text.example.test/v1";
        _settings.Current.PostProcessing.ModelId = "qwen3";
        _textGeneration.Throw = new AiEndpointException(
            "The AI endpoint at https://text.example.test/v1 returned status 500.",
            statusCode: 500,
            detail: "{ \"error\": \"up\u2028\u000B\u0085\u2029set\"" + new string('x', 300) + "\" }");

        PostProcessingFailedEventArgs? reported = null;
        _coordinator.PostProcessingFailed += (_, args) => reported = args;

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.NotNull(reported);
        Assert.DoesNotContain('\u2028', reported.Reason);
        Assert.DoesNotContain('\u2029', reported.Reason);
        Assert.DoesNotContain('\u0085', reported.Reason);
        Assert.DoesNotContain('\v', reported.Reason);
    }

    [Fact]
    public async Task StopAsync_WhenTranscriptionFails_SetsErrorStateAndTypesNothing()
    {
        var ct = TestContext.Current.CancellationToken;

        _speechToText.Throw = new AiEndpointException("The endpoint rejected the audio.", statusCode: 400);

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.Equal(DictationState.Error, _coordinator.State);
        Assert.Equal("The endpoint rejected the audio.", _coordinator.LastError);
        Assert.Empty(_injector.Typed);
        Assert.Empty(_history.GetAll());
    }

    [Fact]
    public async Task StopAsync_WhenNothingWasCaptured_ReturnsToIdleWithoutTranscribing()
    {
        var ct = TestContext.Current.CancellationToken;

        _recorder.Result = PcmAudio.Empty;

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.Equal(DictationState.Idle, _coordinator.State);
        Assert.Empty(_speechToText.Received);
        Assert.Empty(_injector.Typed);
    }

    [Fact]
    public async Task StopAsync_WhenCaptureIsSilent_ReturnsToIdleWithoutTranscribing()
    {
        var ct = TestContext.Current.CancellationToken;

        _recorder.Result = new PcmAudio([0.001f, -0.001f, 0.0005f, -0.0005f], 16_000, 1);

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.Equal(DictationState.Idle, _coordinator.State);
        Assert.Empty(_speechToText.Received);
        Assert.Empty(_injector.Typed);
    }

    [Fact]
    public async Task StopAsync_WhenCaptureHasOnlyAnIsolatedSpike_ReturnsToIdleWithoutTranscribing()
    {
        var ct = TestContext.Current.CancellationToken;

        _recorder.Result = new PcmAudio([0.2f, .. Enumerable.Repeat(0f, 999)], 16_000, 1);

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.Equal(DictationState.Idle, _coordinator.State);
        Assert.Empty(_speechToText.Received);
        Assert.Empty(_injector.Typed);
    }

    [Fact]
    public async Task StopAsync_WhenCaptureIsQuietSpeech_UsesTheConfiguredThreshold()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.SilenceRmsThreshold = 0.001f;
        _recorder.Result = new PcmAudio(Enumerable.Repeat(0.002f, 1_000).ToArray(), 16_000, 1);

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.Equal(DictationState.Idle, _coordinator.State);
        Assert.Single(_speechToText.Received);
        Assert.Equal(["hello there"], _injector.Typed);
    }

    [Fact]
    public async Task StopAsync_PassesTheSelectedInputDeviceToTheRecorder()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.InputDeviceId = "alsa_input.usb-mic";

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.Equal("alsa_input.usb-mic", _recorder.LastDeviceId);
    }

    [Fact]
    public async Task ToggleAsync_AfterAFailedRun_StartsANewCapture()
    {
        var ct = TestContext.Current.CancellationToken;

        _speechToText.Throw = new AiEndpointException("The endpoint rejected the audio.", statusCode: 404);

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.Equal(DictationState.Error, _coordinator.State);

        _speechToText.Throw = null;

        await _coordinator.ToggleAsync(ct);

        Assert.True(_coordinator.IsListening);

        await _coordinator.StopAsync(ct);

        Assert.Equal(2, _recorder.CallCount);
        Assert.Equal(["hello there"], _injector.Typed);
    }

    [Fact]
    public async Task StartAsync_AfterAFailedRun_ListensAgainAndDropsTheStaleError()
    {
        var ct = TestContext.Current.CancellationToken;

        _speechToText.Throw = new AiEndpointException("The endpoint rejected the audio.", statusCode: 404);

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.Equal(DictationState.Error, _coordinator.State);
        Assert.NotNull(_coordinator.LastError);

        _speechToText.Throw = null;

        await _coordinator.StartAsync(ct);

        Assert.True(_coordinator.IsListening);
        Assert.Null(_coordinator.LastError);
    }

    [Fact]
    public async Task StopAsync_WithRecordingsEnabled_KeepsTheAudioOnDisk()
    {
        var ct = TestContext.Current.CancellationToken;

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        var entry = Assert.Single(_history.GetAll());

        Assert.NotNull(entry.AudioFileName);
        Assert.True(_recordings.Exists(entry.AudioFileName));
        Assert.Equal(_speechToText.Received[0], _recordings.Read(entry.AudioFileName));
    }

    [Fact]
    public async Task StopAsync_WithRecordingsDisabled_KeepsNoAudio()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.KeepRecordings = false;

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        var entry = Assert.Single(_history.GetAll());

        Assert.Null(entry.AudioFileName);
        AssertNoAudioFiles();
    }

    [Fact]
    public async Task StopAsync_WhenTheTranscriptionIsEmpty_LeavesNoRecordingBehind()
    {
        var ct = TestContext.Current.CancellationToken;

        _speechToText.Text = "   ";

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.Empty(_history.GetAll());
        AssertNoAudioFiles();
    }

    [Fact]
    public async Task StopAsync_WithADictionaryEntry_TypesTheTermAndKeepsTheRawTranscription()
    {
        var ct = TestContext.Current.CancellationToken;

        await _dictionary.CreateAsync("control are", "ControlR", ct);
        _speechToText.Text = "open control are settings";

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.Equal(["open ControlR settings"], _injector.Typed);

        var entry = Assert.Single(_history.GetAll());
        Assert.Equal("open ControlR settings", entry.Text);
        Assert.Equal("open control are settings", entry.Transcription);
    }

    [Fact]
    public async Task StopAsync_WithDictionaryEntries_SendsTheTermsAsAHint()
    {
        var ct = TestContext.Current.CancellationToken;

        await _dictionary.CreateAsync("control are", "ControlR", ct);

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.Equal("ControlR", Assert.Single(_speechToText.InitialPrompts));
    }

    [Fact]
    public async Task StopAsync_WhenTheHintIsDisabled_SendsNoHint()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.Dictionary.HintFirstPassEnabled = false;
        await _dictionary.CreateAsync("control are", "ControlR", ct);

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        Assert.Null(Assert.Single(_speechToText.InitialPrompts));
    }

    [Fact]
    public async Task StopAsync_WithPostProcessing_FeedsTheEntriesToThePrompt()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.PostProcessing.Enabled = true;
        _settings.Current.PostProcessing.Endpoint = "https://text.example.test/v1";
        _settings.Current.PostProcessing.ModelId = "qwen3";
        await _dictionary.CreateAsync("control are", "ControlR", ct);

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        var prompt = Assert.Single(_textGeneration.Prompts);
        Assert.Contains("\"control are\" -> \"ControlR\"", prompt.System);
    }

    [Fact]
    public async Task StopAsync_WhenPostProcessingExcludesTheDictionary_OmitsTheCorrectionBlock()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.PostProcessing.Enabled = true;
        _settings.Current.PostProcessing.Endpoint = "https://text.example.test/v1";
        _settings.Current.PostProcessing.ModelId = "qwen3";
        _settings.Current.Dictionary.IncludeInPostProcessingEnabled = false;
        await _dictionary.CreateAsync("control are", "ControlR", ct);

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        var prompt = Assert.Single(_textGeneration.Prompts);
        Assert.DoesNotContain("\"ControlR\"", prompt.System);
        Assert.DoesNotContain("\"ControlR\"", prompt.User);
    }

    [Fact]
    public async Task StopAsync_WithPostProcessing_FeedsTheSpokenCommandsToThePrompt()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.PostProcessing.Enabled = true;
        _settings.Current.PostProcessing.Endpoint = "https://text.example.test/v1";
        _settings.Current.PostProcessing.ModelId = "qwen3";

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        var prompt = Assert.Single(_textGeneration.Prompts);
        Assert.Contains("Opens with \"quote\" and closes with \"no quote\"", prompt.System);
    }

    [Fact]
    public async Task StopAsync_WithEverySpokenCommandDisabled_OmitsTheCommandBlock()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.PostProcessing.Enabled = true;
        _settings.Current.PostProcessing.Endpoint = "https://text.example.test/v1";
        _settings.Current.PostProcessing.ModelId = "qwen3";
        _settings.Current.SpeechCommands.DisabledBuiltInIds = [.. BuiltInSpeechCommands.All.Select(command => command.Id)];

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        var prompt = Assert.Single(_textGeneration.Prompts);
        Assert.DoesNotContain("Opens with \"quote\"", prompt.System);
        Assert.DoesNotContain("Opens with \"quote\"", prompt.User);
    }

    [Fact]
    public async Task StopAsync_WithPostProcessingAndADictionaryEntry_FeedsTheReplacedText()
    {
        var ct = TestContext.Current.CancellationToken;

        _settings.Current.PostProcessing.Enabled = true;
        _settings.Current.PostProcessing.Endpoint = "https://text.example.test/v1";
        _settings.Current.PostProcessing.ModelId = "qwen3";
        await _dictionary.CreateAsync("control are", "ControlR", ct);
        _speechToText.Text = "open control are settings";

        await _coordinator.StartAsync(ct);
        await _coordinator.StopAsync(ct);

        var prompt = Assert.Single(_textGeneration.Prompts);
        Assert.Contains("open ControlR settings", prompt.User);
        Assert.DoesNotContain("open control are settings", prompt.User);
    }

    // The limit fires on a timer inside the run, so the take finishes a moment after the event.
    private async Task WaitUntilIdleAsync(CancellationToken ct)
    {
        var started = DateTime.UtcNow;

        while (_coordinator.State != DictationState.Idle)
        {
            Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(10), "The dictation run never finished.");
            await Task.Delay(25, ct);
        }
    }

    private void AssertNoAudioFiles()
    {
        Assert.DoesNotContain(_fileStore.Paths, path => path.StartsWith(new TestPlatformPaths().AudioDirectory, StringComparison.Ordinal));
    }

    private DictationCoordinator Create(SettingsService settings)
    {
        return Create(settings, NullLogger<DictationCoordinator>.Instance);
    }

    private DictationCoordinator Create(SettingsService settings, ILogger<DictationCoordinator> logger)
    {
        var prompts = new PromptService(new TestPlatformPaths(), _fileStore, settings);

        return new DictationCoordinator(
            _recorder,
            _recordings,
            _speechToText,
            _textGeneration,
            prompts,
            _dictionary,
            _speechCommands,
            _history,
            _injector,
            settings,
            new FakeTimeProvider(),
            logger);
    }
}

internal sealed class RecordingLogger : ILogger<DictationCoordinator>
{
    public List<LogLevel> Levels { get; } = [];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        Levels.Add(logLevel);
    }
}
