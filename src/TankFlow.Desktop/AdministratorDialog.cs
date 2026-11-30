using TankFlow.API;

namespace TankFlow.Desktop;

internal sealed class AdministratorDialog : Form
{
    private readonly TextBox _password = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
    private readonly TextBox _confirmation = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
    public string Password => _password.Text;

    public AdministratorDialog()
    {
        Text = "Configurar TankFlow";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ClientSize = new Size(410, 235);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 6 };
        var save = new Button { Text = "Criar conta", AutoSize = true };
        var cancel = new Button { Text = "Cancelar", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.Add(save);
        buttons.Controls.Add(cancel);
        layout.Controls.Add(new Label { Text = "Crie a senha da conta admin. Guarde-a para entrar no TankFlow.", Dock = DockStyle.Fill, AutoSize = true });
        layout.Controls.Add(new Label { Text = $"Senha (mínimo de {DesktopInstallation.MinimumPasswordLength} caracteres)", AutoSize = true });
        layout.Controls.Add(_password);
        layout.Controls.Add(new Label { Text = "Confirme a senha", AutoSize = true });
        layout.Controls.Add(_confirmation);
        layout.Controls.Add(buttons);
        AcceptButton = save;
        CancelButton = cancel;
        Controls.Add(layout);
        save.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(Password) || Password.Length < DesktopInstallation.MinimumPasswordLength || Password != _confirmation.Text)
            {
                MessageBox.Show(this, "A senha precisa ter pelo menos 12 caracteres e ser igual à confirmação.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            DialogResult = DialogResult.OK;
        };
    }
}
