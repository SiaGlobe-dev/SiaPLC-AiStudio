/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.IO;
using System.Text;
using Avalonia.Threading;

namespace SiaPLC.AiStudio;

/// <summary>
/// Одна копия на всю машину, а не на сессию RDP. Вторая копия будит
/// первую через глобальное событие и уходит.
/// </summary>
internal static class SingleInstance
{
    private const string MutexName = @"Global\SiaPLC-AiStudio_SingleInstance";
    private const string ShowEventName = @"Global\SiaPLC-AiStudio_ShowWindow";

    private static Mutex? _mutex;
    private static EventWaitHandle? _show;
    private static volatile bool _stop;

    // Рядом с EXE, а не в LocalApplicationData: SiaPublish запускает программу
    // в окружении службы, где SpecialFolder может не совпадать с оболочкой
    // пользователя. Обе копии одного установленного EXE видят один файл.
    private static string PendingAuditFile => Path.Combine(AppContext.BaseDirectory, "audit-request.path");

    public static bool TryAcquire()
    {
        try
        {
            _mutex = new Mutex(true, MutexName, out var first);
            if (!first)
            {
                _mutex.Dispose();
                _mutex = null;
                return false;
            }

            _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            try { File.Delete(PendingAuditFile); } catch { }
            var thread = new Thread(Listen) { IsBackground = true, Name = "SiaPLC-AiStudio-show" };
            thread.Start();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            // Мьютекс уже создан другой копией с другими правами.
            return false;
        }
        catch (Exception ex)
        {
            Program.Log("один экземпляр: " + ex.Message);
            return false;
        }
    }

    /// Вторая копия: та же сессия — будим окно; другая сессия — сообщение.
    public static void RequestShow(string? auditFolder = null)
    {
        var current = Process.GetCurrentProcess().SessionId;
        var session = FindRunningSession();

        if (session is int other && other != current)
        {
            ShowAlreadyRunning(other);
            return;
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(auditFolder))
            {
                // Передаём папку первой копии до события: она откроет Аудит после показа окна.
                Directory.CreateDirectory(Path.GetDirectoryName(PendingAuditFile)!);
                File.WriteAllText(PendingAuditFile, auditFolder.Trim(), new UTF8Encoding(false));
            }

            using var ev = EventWaitHandle.OpenExisting(ShowEventName);
            // Первая копия могла ещё поднимать окно: будим несколько раз.
            for (var i = 0; i < 10; i++)
            {
                ev.Set();
                Thread.Sleep(150);
            }
        }
        catch (Exception ex)
        {
            Program.Log("показать окно: " + ex.Message);
        }
    }

    public static void Dispose()
    {
        _stop = true;

        try { _show?.Set(); } catch { }
        try { _show?.Dispose(); } catch { }
        _show = null;

        try
        {
            if (_mutex is not null)
            {
                _mutex.ReleaseMutex();
            }
        }
        catch { }

        _mutex?.Dispose();
        _mutex = null;
    }

    private static void Listen()
    {
        while (!_stop)
        {
            try
            {
                _show?.WaitOne();
            }
            catch
            {
                return;
            }

            if (_stop)
            {
                return;
            }

            try
            {
                string? folder = null;
                try
                {
                    if (File.Exists(PendingAuditFile))
                    {
                        folder = File.ReadAllText(PendingAuditFile).Trim();
                        File.Delete(PendingAuditFile);
                    }
                }
                catch
                {
                    folder = null;
                }

                if (!string.IsNullOrWhiteSpace(folder))
                {
                    Dispatcher.UIThread.Post(() => App.OpenAuditFromSecondInstance(folder));
                }
                else
                {
                    Dispatcher.UIThread.Post(App.ShowMainWindow);
                }
            }
            catch
            {
                // приложение ещё не подняло диспетчер — следующая попытка
            }
        }
    }

    private static int? FindRunningSession()
    {
        try
        {
            var current = Process.GetCurrentProcess().Id;
            foreach (var process in Process.GetProcessesByName("SiaPLC-AiStudio"))
            {
                try
                {
                    if (process.Id != current)
                    {
                        return process.SessionId;
                    }
                }
                finally
                {
                    process.Dispose();
                }
            }
        }
        catch
        {
            // не смогли посмотреть — попробуем событие
        }

        return null;
    }

    private static void ShowAlreadyRunning(int session)
    {
        try
        {
            MessageBoxW(IntPtr.Zero,
                "SiaPLC-AiStudio уже работает в другой сессии (сессия " + session + ").\n" +
                "Второй экземпляр не запускается.",
                "SiaPLC-AiStudio",
                0x00040040); // MB_TOPMOST | MB_ICONINFORMATION
        }
        catch { }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
}
