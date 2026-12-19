using System;
using System.IO;

namespace Hush.Speech;

internal sealed record ModelFiles(string Encoder, string Decoder, string Joiner, string Tokens, string Detector)
{
    // Pin each set together. Mixing English v2 and multilingual v3 components can
    // produce an incompatible graph even when every file exists on disk.
    public static ModelFiles Verify(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        string root = Path.GetFullPath(directory);
        string tokens = Path.Combine(root, "tokens.txt");
        bool englishOnly = ModelIntegrity.Hash(tokens) switch
        {
            "EC182B70DD42113AFF6C5372C75CAC58C952443EB22322F57BBD7F53977D497D" => true,
            "D58544679EA4BC6AC563D1F545EB7D474BD6CFA467F0A6E2C1DC1C7D37E3C35D" => false,
            _ => throw InvalidModel("tokens.txt")
        };

        string Check(string name, string expected)
        {
            string path = Path.Combine(root, name);
            if (ModelIntegrity.Hash(path) != expected)
                throw InvalidModel(name);
            return path;
        }

        string detector = Check("silero_vad.onnx", "9E2449E1087496D8D4CABA907F23E0BD3F78D91FA552479BB9C23AC09CBB1FD6");
        string decoder = Check("decoder.int8.onnx", englishOnly
            ? "4D097BAE3BAC5C96018D5293BA39F1B657296102B142AFFDA40378F38B020F41"
            : "0222A86147299D4DEE90EDF95B6D13827EDB42AD8B7C9CF0B2582F030937C0B5");
        string joiner = Check("joiner.int8.onnx", englishOnly
            ? "77A29F3E5AC7D37074E0AF465391B80F314015D5B97F0F90C6C7767F1D56F428"
            : "CBD02F3696E9944970111FB439D9C3FD365A80374565F13F2B9C7007D253FC98");
        string encoder = Check("encoder.int8.onnx", englishOnly
            ? "92A10BD9C23936EA0566C29F963BC57C2A5DF4261B6A8921C39ABEA66557CA8B"
            : "269C3819B33395C9A85B68AFA6378D76CB52CCB2F38CB9E657285C23E0A1EBE8");
        return new ModelFiles(encoder, decoder, joiner, tokens, detector);
    }

    private static InvalidDataException InvalidModel(string name) =>
        new($"The speech model file {name} is damaged or incompatible. Restore the bundled model files.");
}
