using System.Windows;

namespace Checkpoint;

// "Oyunları bul" sırasında işlemler bitene kadar açık kalan ilerleme penceresi.
public partial class ScanProgressWindow : Window
{
    private bool _closed;
    private bool _finish;

    // İptal'e basılınca ya da pencere kapatılmak istenince tetiklenir; işlem döngüsü buna bakar.
    public bool IsCancelled { get; private set; }

    public ScanProgressWindow()
    {
        InitializeComponent();
        Closed += (_, _) => _closed = true;
        // Pencere kapatma isteği (Alt+F4) işlemi kesmek sayılır; pencere işlem bitince kapanır.
        Closing += (_, e) => { if (!_finish) { e.Cancel = true; RequestCancel(); } };
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => RequestCancel();

    private void RequestCancel()
    {
        if (IsCancelled || _closed) return;
        IsCancelled = true;
        CancelButton.IsEnabled = false;
        Detail.Text = L.I["Cancelling"];
    }

    public void Report(double percent, string? detail = null)
    {
        if (_closed || IsCancelled) return;
        var value = Math.Clamp(percent, 0, 100);
        Bar.Value = value;
        Percent.Text = $"%{value:0}";
        if (!string.IsNullOrEmpty(detail)) Detail.Text = detail;
    }

    public void Finish()
    {
        _finish = true;
        if (!_closed) Close();
    }
}
