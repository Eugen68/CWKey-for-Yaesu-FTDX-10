// HF-Sun-SDR — decodificatore CW per SunSDR (TCI)
// Testo dello skimmer con i rapporti RST (599, 5NN, 579…) in grassetto giallo.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using HfSunSdr.Morse;

namespace HfSunSdr.App
{
    /// <summary>TextBlock che scrive <see cref="Source"/> e mette in evidenza i rapporti RST.</summary>
    public sealed class ReportText : TextBlock
    {
        public static readonly StyledProperty<string?> SourceProperty = AvaloniaProperty.Register<ReportText, string?>(nameof(Source));

        /// <summary>Giallo dei rapporti (come il nominativo «Gold», ma più chiaro).</summary>
        public static readonly IBrush ReportBrush = new SolidColorBrush(Color.FromRgb(255, 225, 40));

        public string? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

        /// <summary>Il proprio nominativo: nel testo in bianco su rosso (qualcuno ci chiama). Lo imposta la finestra.</summary>
        public static string OwnCall { get; set; } = "";
        public static readonly IBrush OwnBack = new SolidColorBrush(Color.FromRgb(200, 30, 30));

        /// <summary>La parola è il proprio nominativo (anche con /P, /QRP… o un prefisso davanti).</summary>
        public static bool IsOwn(string w)
        {
            string own = OwnCall;
            if (own.Length < 3) return false;
            w = w.Trim('?', '.', ',').ToUpperInvariant();
            return w == own || System.Array.IndexOf(w.Split('/'), own) >= 0;
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == SourceProperty) Rebuild(change.GetNewValue<string?>() ?? "");
        }

        private void Rebuild(string text)
        {
            var inl = Inlines ??= new InlineCollection();
            inl.Clear();
            if (!Rst.HasReport(text) && (OwnCall.Length < 3 || text.IndexOf(OwnCall, System.StringComparison.OrdinalIgnoreCase) < 0)) { inl.Add(new Run(text)); return; }
            // parola per parola, spazi compresi: solo i rapporti cambiano aspetto
            int i = 0, plain = 0;
            while (i < text.Length)
            {
                if (text[i] == ' ') { i++; continue; }
                int j = i;
                while (j < text.Length && text[j] != ' ') j++;
                if (IsOwn(text[i..j]))
                {
                    if (i > plain) inl.Add(new Run(text[plain..i]));
                    inl.Add(new Run(text[i..j]) { FontWeight = FontWeight.Bold, Foreground = Brushes.White, Background = OwnBack });
                    plain = j;
                }
                else if (Rst.IsReport(text[i..j]))
                {
                    if (i > plain) inl.Add(new Run(text[plain..i]));
                    inl.Add(new Run(text[i..j]) { FontWeight = FontWeight.Bold, Foreground = ReportBrush });
                    plain = j;
                }
                i = j;
            }
            if (plain < text.Length) inl.Add(new Run(text[plain..]));
        }
    }
}
