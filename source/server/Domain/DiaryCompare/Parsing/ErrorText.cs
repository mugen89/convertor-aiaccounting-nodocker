// Web edition: began as a copy of the standalone app "Sravnenie na dnevnici"
// (DiaryCompare.Core). Since 2026-11-17 it is developed here only: the NAP side is NAP's
// „Справка за обявени продажби…“ report (docs/DIARY_COMPARE.md); the standalone app and
// tools/DiaryCompareVerify no longer apply. Scheti.Web.csproj has no implicit usings and
// no nullable context, hence this header.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
// ---- end of web-edition header ----
namespace DiaryCompare.Core.Parsing;

/// <summary>A file that is clearly not a diary (PDF, web page, empty…). The message is ready to show to the user.</summary>
public sealed class SourceFormatException(string message) : Exception(message);

/// <summary>Plain Bulgarian explanations of technical errors – what happened and what to do.</summary>
public static class ErrorText
{
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);

    public static bool IsFileLocked(Exception ex) => ex is IOException { HResult: SharingViolation or LockViolation };

    /// <summary>Why a file could not be read.</summary>
    public static string ForRead(Exception ex, string fileName)
    {
        var name = $"„{fileName}“";
        return ex switch
        {
            SourceFormatException => ex.Message,
            FileNotFoundException => $"Файлът {name} не е намерен – възможно е да е преместен, преименуван или изтрит.",
            DirectoryNotFoundException => $"Папката на файла {name} не е намерена – възможно е да е преместена или изтрита.",
            PathTooLongException => $"Пътят до файла {name} е твърде дълъг. Преместете файла в папка с по-кратко име.",
            UnauthorizedAccessException => $"Нямате права за достъп до файла {name}. Копирайте го в своя папка (напр. „Документи“) и опитайте отново.",
            _ when IsFileLocked(ex) => $"Файлът {name} е отворен в друга програма (например Excel). Затворете го там и опитайте отново.",
            IOException => $"Файлът {name} не може да бъде прочетен от диска. Ако е на мрежово устройство или флашка, копирайте го на компютъра.",
            OutOfMemoryException => $"Файлът {name} е твърде голям за обработка.",
            InvalidDataException => $"Файлът {name} е повреден или не е в очаквания формат.",
            _ when ex.GetType().Name == "InvalidPasswordException" =>
                $"Файлът {name} е защитен с парола. Отворете го в Excel, премахнете паролата, запишете го и опитайте отново.",
            _ when ex.GetType().Namespace?.StartsWith("ExcelDataReader", StringComparison.Ordinal) == true =>
                $"Файлът {name} не може да бъде прочетен като Excel файл – възможно е да е повреден. " +
                "Отворете го в Excel и го запишете отново („Запиши като“ → „Работна книга на Excel“).",
            _ => $"Файлът {name} не може да бъде прочетен поради неочаквана грешка.",
        };
    }

    /// <summary>Why a report could not be saved.</summary>
    public static string ForSave(Exception ex, string fileName) => ex switch
    {
        UnauthorizedAccessException => "Нямате права да записвате в избраната папка. Изберете друга папка (например „Документи“).",
        _ when IsFileLocked(ex) => $"Файлът „{fileName}“ е отворен в Excel. Затворете го и опитайте отново или изберете друго име.",
        DirectoryNotFoundException => "Избраната папка не съществува. Изберете друга папка.",
        IOException => $"Файлът „{fileName}“ не може да бъде записан. Проверете дали има свободно място и дали папката е достъпна.",
        _ => $"Файлът „{fileName}“ не може да бъде записан поради неочаквана грешка.",
    };

    /// <summary>Technical details for support (kept out of the main message).</summary>
    public static string Technical(Exception ex) => $"{ex.GetType().FullName}: {ex.Message}";

    public const string NotADiary =
        "Файлът не прилича нито на справка от НАП, нито на дневник за покупките. Очаква се: от НАП – справката „Обявени продажби " +
        "от регистрирани по ЗДДС лица към ЗЛ“ (Excel); от Счетоводство+ – Excel файл с надпис „ДНЕВНИК ПОКУПКИ“ и ред с номерата " +
        "на колоните (1, 2, … 15), или натрупаният дневник като текстов файл (CSV) с колони, разделени с „|“; от Microinvest " +
        "Делта Pro – Excel файлът с ДДС дневниците и декларацията; от всяка счетоводна програма – дневникът за покупките във " +
        "формата за НАП (ПОКУПКИ.TXT).";
}
