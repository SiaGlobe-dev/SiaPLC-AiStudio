/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaPLC.AiStudio.Models;

/// <summary>Человекочитаемые названия типов устройств: в JSON-шаблонах они латиницей.</summary>
public static class ProgramsDemoLabel
{
    public static string Device(string kind) => kind switch
    {
        "autoclave" => "Автоклав",
        "greenhouse" => "Теплица",
        "clock7" => "Часы 7 сегментов",
        "elka" => "Ёлка / гирлянда",
        "irrigation" => "Полив",
        "boiler" => "Котёл",
        _ => kind
    };
}
