/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Text.Json;

namespace SiaPLC.AiStudio.Services;

/// <summary>Рабочие настройки локального редактора JSON из config.json рядом с EXE.</summary>
public static class EditorSandboxSettings
{
    public const int DefaultPort = 48845;

    public static int ReadPort(string baseDirectory)
    {
        try
        {
            var path = Path.Combine(baseDirectory, "config.json");
            if (!File.Exists(path))
            {
                return DefaultPort;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("editorPort", out var value)
                && value.TryGetInt32(out var port)
                && port is >= 1024 and <= 65535)
            {
                return port;
            }
        }
        catch
        {
            // битый или старый config.json — порт редактора по умолчанию
        }

        return DefaultPort;
    }
}
