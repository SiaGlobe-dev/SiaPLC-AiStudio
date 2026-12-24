/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SiaPLC.AiStudio.Hardware;

namespace SiaPLC.AiStudio.Services;

/// <summary>
/// Читает и меняет стандарт сети (Standards\Network.json): флаг веб-авторизации,
/// чтобы на стенде панель открывалась без пароля, а в реальной работе — с паролем.
/// Значения из файла вшиваются в прошивку при генерации, поэтому после смены флага
/// нужна повторная генерация и прошивка.
/// </summary>
public sealed class NetworkStandardService : INetworkStandardService
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

    public string FilePath => NetworkStandard.FilePath;

    public string LastError { get; private set; } = string.Empty;

    public bool WebAuth => NetworkStandard.Load()?.WebAuth ?? true;

    public bool SetWebAuth(bool enabled)
    {
        LastError = string.Empty;
        try
        {
            if (!File.Exists(FilePath))
            {
                LastError = "нет файла стандарта сети: " + FilePath;
                return false;
            }

            var node = JsonNode.Parse(File.ReadAllText(FilePath, Encoding.UTF8)) as JsonObject;
            if (node is null)
            {
                LastError = "Network.json — не JSON-объект: " + FilePath;
                return false;
            }

            node["webAuth"] = enabled;
            var text = node.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(FilePath, text + Environment.NewLine, Utf8NoBom);
            return true;
        }
        catch (Exception exception)
        {
            LastError = exception.Message;
            return false;
        }
    }
}
