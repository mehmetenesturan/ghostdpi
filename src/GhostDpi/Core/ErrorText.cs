using System;
using System.ComponentModel;

namespace GhostDpi
{
    internal enum ProtectionErrorKind
    {
        General,
        MissingFiles,
        ServiceFailed,
        ExitedImmediately,
        Timeout,
        AccessDenied,
    }

    /// <summary>A failure the user can understand and act on (message is Turkish, ready to show).</summary>
    internal sealed class ProtectionException : Exception
    {
        public ProtectionException(ProtectionErrorKind kind, string message, int win32Code = 0, Exception inner = null)
            : base(message, inner)
        {
            Kind = kind;
            Win32Code = win32Code;
        }

        public ProtectionErrorKind Kind { get; }
        public int Win32Code { get; }

        public static ProtectionException FromWin32(int code, string operation)
        {
            var kind = code == 5 ? ProtectionErrorKind.AccessDenied
                : code == 2 || code == 3 ? ProtectionErrorKind.MissingFiles
                : ProtectionErrorKind.ServiceFailed;
            return new ProtectionException(kind, operation + ": " + ErrorText.ForWin32(code), code, new Win32Exception(code));
        }
    }

    /// <summary>Turkish explanations for Windows error codes seen when managing the service.</summary>
    internal static class ErrorText
    {
        public static string ForWin32(int code)
        {
            switch (code)
            {
                case 2:
                case 3:
                    return "goodbyedpi dosyaları bulunamadı. Antivirüs silmiş olabilir: GhostDPI'ı yeniden kur "
                        + "ve kurulum klasörünü antivirüs istisnalarına ekle.";
                case 5:
                    return "Erişim reddedildi. GhostDPI'ı yönetici olarak çalıştır.";
                case 193:
                case 216:
                    return "goodbyedpi.exe bu Windows sürümüyle uyumsuz ya da bozuk. GhostDPI'ı yeniden kur.";
                case 577:
                    return "Windows, WinDivert sürücüsünün imzasını doğrulayamadı. Windows güncellemelerini yükle "
                        + "ve GhostDPI'ı yeniden kur.";
                case 1053:
                    return "Servis zamanında yanıt vermedi. WinDivert başka bir program (başka bir DPI aracı) "
                        + "tarafından kullanılıyor olabilir.";
                case 1058:
                    return "Servis devre dışı bırakılmış.";
                case 1060:
                    return "GhostDPI servisi yüklü değil.";
                case 1072:
                    return "Servis silinmek üzere işaretli. 'Hizmetler' penceresi açıksa kapatıp tekrar dene.";
                case 1073:
                    return "Servis zaten var.";
                case 1275:
                    return "Windows sürücünün yüklenmesini engelledi (Windows Güvenliği ya da antivirüs).";
                case 1450:
                case 1455:
                    return "Sistem kaynakları yetersiz. Bilgisayarı yeniden başlatıp tekrar dene.";
                default:
                    return new Win32Exception(code).Message + " (kod " + code + ")";
            }
        }

        /// <summary>Text for any exception surfaced to the user.</summary>
        public static string ForException(Exception ex)
        {
            if (ex is AggregateException aggregate && aggregate.InnerExceptions.Count == 1)
            {
                ex = aggregate.InnerExceptions[0];
            }
            switch (ex)
            {
                case ProtectionException protection:
                    return protection.Message;
                case Win32Exception win32:
                    return ForWin32(win32.NativeErrorCode);
                case UnauthorizedAccessException _:
                    return ForWin32(5);
                case TimeoutException _:
                    return "İşlem zaman aşımına uğradı. Tekrar dene.";
                default:
                    return ex.Message;
            }
        }
    }
}
