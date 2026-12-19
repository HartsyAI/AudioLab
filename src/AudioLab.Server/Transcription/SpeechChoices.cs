using AudioLab.Core.Transcription;
using HartsyInference.ModelAssets.Tokenizers;

namespace AudioLab.Server.Transcription;

/// <summary>Check the captured settings before a job can reach Whisper. Unsupported requests must never silently change task.</summary>
internal static class SpeechChoices
{
    internal static SpeechModelChoice Checked(SpeechModelChoice choice)
    {
        if (choice.Options is not { } options)
        {
            return choice;
        }
        if (!SpeechModelCatalog.Multilingual(choice.Model))
        {
            throw new SpeechModelChoiceException("This model does not accept language or translation options.");
        }
        if (options.Translate && !SpeechModelCatalog.CanTranslate(choice.Model))
        {
            throw new SpeechModelChoiceException("Choose a multilingual model that supports translation to English.");
        }
        string code = options.Language.Trim().ToLowerInvariant();
        bool hasCantonese = choice.Model is "whisper:large-v3" or "whisper:turbo";
        if (!WhisperTokenizer.Languages.Contains(code, StringComparer.Ordinal) || code == "yue" && !hasCantonese)
        {
            throw new SpeechModelChoiceException("Choose a supported source language code, such as en, es or fr.");
        }
        return choice with { Options = code == "en" && !options.Translate ? null : new SpeechOptions(code, options.Translate) };
    }
}
