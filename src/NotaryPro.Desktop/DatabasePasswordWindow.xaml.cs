using System.Windows;
using System.Windows.Controls;

namespace NotaryPro.Desktop;

public partial class DatabasePasswordWindow : Window
{
    private readonly bool _creating;

    public DatabasePasswordWindow(bool creating)
    {
        InitializeComponent();
        _creating = creating;

        ModeDescriptionText.Text = creating
            ? "هذه أول مرة. أنشئ عبارة مرور قوية لا تقل عن 12 محرفاً، واحتفظ بها في مكان آمن. لا يمكن استعادة البيانات إذا فُقدت."
            : "أدخل عبارة المرور لفتح قاعدة البيانات المشفّرة الموجودة على هذا الجهاز.";

        ConfirmPanel.Visibility = creating ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) => PassphraseBox.Focus();
    }

    public string EnteredPassphrase => PassphraseBox.Password;

    public void ClearPassword()
    {
        PassphraseBox.Clear();
        ConfirmPassphraseBox.Clear();
    }

    private void Continue_Click(object sender, RoutedEventArgs e)
    {
        var passphrase = PassphraseBox.Password;
        if (passphrase.Length < 12)
        {
            MessageBox.Show(
                this,
                "يجب أن تتكون عبارة المرور من 12 محرفاً على الأقل.",
                "عبارة مرور غير كافية",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            PassphraseBox.Focus();
            return;
        }

        if (_creating && !string.Equals(
                passphrase, ConfirmPassphraseBox.Password, StringComparison.Ordinal))
        {
            MessageBox.Show(
                this,
                "عبارتا المرور غير متطابقتين.",
                "تأكيد عبارة المرور",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            ConfirmPassphraseBox.Clear();
            ConfirmPassphraseBox.Focus();
            return;
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
