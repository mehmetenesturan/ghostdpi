namespace GhostDpi
{
    internal enum Tone
    {
        Positive,
        Negative,
        Neutral,
        Warning,
    }

    internal sealed class UiInputs
    {
        public SvcState State;
        public bool Busy;
        public bool Tuning;
        public string BusyText;
        public string BusyDetail;
        public bool Degraded;
        public ProtectionScope Scope;
        public bool Verified;
        public string ProfileText;
    }

    /// <summary>What the main window and the tray show; computed without any UI code.</summary>
    internal sealed class UiState
    {
        public string Status;
        public Tone StatusTone;
        public string ButtonText;
        public Tone ButtonTone;
        public bool ButtonEnabled = true;
        public bool ButtonCancels;
        public string Hint = "";
        public string Detail = "";
        public Tone TrayTone;
        public string TrayText;
        public bool CanStart;
        public bool CanStop;
    }

    internal static class UiStateMapper
    {
        /// <summary>NotifyIcon.Text throws above 63 characters on .NET Framework.</summary>
        public const int MaxTrayText = 63;

        public static UiState Map(UiInputs input)
        {
            UiState state;
            if (input.Tuning)
            {
                state = new UiState
                {
                    Status = input.BusyText ?? "Otomatik ayarlanıyor...",
                    StatusTone = Tone.Neutral,
                    ButtonText = "İPTAL",
                    ButtonTone = Tone.Neutral,
                    ButtonCancels = true,
                    Hint = input.BusyDetail ?? "",
                    Detail = "Uygun yöntem aranıyor; birkaç dakika sürebilir",
                    TrayTone = Tone.Neutral,
                    TrayText = "GhostDPI - otomatik ayarlanıyor",
                };
            }
            else if (input.Busy)
            {
                state = new UiState
                {
                    Status = input.BusyText ?? "Bekleyin...",
                    StatusTone = Tone.Neutral,
                    ButtonText = "...",
                    ButtonTone = Tone.Neutral,
                    ButtonEnabled = false,
                    Hint = input.BusyDetail ?? "",
                    TrayTone = Tone.Neutral,
                    TrayText = "GhostDPI - bekleyin",
                };
            }
            else
            {
                switch (input.State)
                {
                    case SvcState.Running:
                        state = input.Degraded ? Degraded(input) : Active(input);
                        break;
                    case SvcState.Stopped:
                    case SvcState.NotInstalled:
                        state = new UiState
                        {
                            Status = "●  KAPALI",
                            StatusTone = Tone.Negative,
                            ButtonText = "START",
                            ButtonTone = Tone.Positive,
                            Hint = input.Verified
                                ? "Başlatmak için butona bas"
                                : "İlk başlatmada uygun yöntem otomatik bulunur",
                            Detail = input.Verified ? input.ProfileText ?? "" : "",
                            TrayTone = Tone.Negative,
                            TrayText = "GhostDPI - kapalı",
                            CanStart = true,
                        };
                        break;
                    default:
                        state = new UiState
                        {
                            Status = "●  MEŞGUL",
                            StatusTone = Tone.Neutral,
                            ButtonText = "...",
                            ButtonTone = Tone.Neutral,
                            ButtonEnabled = false,
                            Hint = "Servis durum değiştiriyor...",
                            TrayTone = Tone.Neutral,
                            TrayText = "GhostDPI - meşgul",
                        };
                        break;
                }
            }
            state.TrayText = Truncate(state.TrayText, MaxTrayText);
            return state;
        }

        private static UiState Active(UiInputs input)
        {
            return new UiState
            {
                Status = "●  KORUMA AKTİF",
                StatusTone = Tone.Positive,
                ButtonText = "STOP",
                ButtonTone = Tone.Negative,
                Hint = ActiveHint(input.Scope) + " · durdurmak için butona bas",
                Detail = input.ProfileText ?? "",
                TrayTone = Tone.Positive,
                TrayText = "GhostDPI - koruma aktif",
                CanStop = true,
            };
        }

        private static string ActiveHint(ProtectionScope scope)
        {
            switch (scope)
            {
                case ProtectionScope.Browser:
                    return "Discord ve tarayıcıda aktif";
                case ProtectionScope.General:
                    return "Tüm internette aktif";
                default:
                    return "Discord kullanılabilir";
            }
        }

        private static UiState Degraded(UiInputs input)
        {
            return new UiState
            {
                Status = "●  AKTİF · BAĞLANTI SORUNLU",
                StatusTone = Tone.Warning,
                ButtonText = "STOP",
                ButtonTone = Tone.Negative,
                Hint = "Discord'a ulaşılamıyor · Ayarlar'dan Otomatik Ayarla'yı dene",
                Detail = input.ProfileText ?? "",
                TrayTone = Tone.Warning,
                TrayText = "GhostDPI - aktif, Discord'a ulaşılamıyor",
                CanStop = true,
            };
        }

        internal static string Truncate(string text, int max)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= max)
            {
                return text ?? "";
            }
            return text.Substring(0, max - 1) + "…";
        }
    }
}
