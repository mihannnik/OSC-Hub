namespace OSC.Hub.Launcher;

internal static class LauncherDialogs
{
    public static void ShowActions(
        string title,
        string message,
        IReadOnlyList<(string Label, Func<bool> Action)> actions,
        Action? onClose = null) =>
        ShowActions(title, message, 100, actions, onClose);

    public static void ShowActions(
        string title,
        string message,
        int messageHeight,
        IReadOnlyList<(string Label, Func<bool> Action)> actions,
        Action? onClose = null)
    {
        var useVerticalButtons = actions.Count > 2;
        var buttonPanelHeight = useVerticalButtons ? actions.Count * 40 + 24 : 48;
        using var form = new Form
        {
            Text = title,
            Width = useVerticalButtons ? 560 : 520,
            Height = 24 + messageHeight + buttonPanelHeight + 40,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterScreen,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = true
        };

        var resolved = false;
        var label = new Label
        {
            Text = message,
            AutoSize = false,
            Left = 20,
            Top = 20,
            Width = form.ClientSize.Width - 40,
            Height = messageHeight,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };

        var buttonPanel = new FlowLayoutPanel
        {
            FlowDirection = useVerticalButtons ? FlowDirection.TopDown : FlowDirection.RightToLeft,
            Dock = DockStyle.Bottom,
            Height = buttonPanelHeight,
            Padding = new Padding(12, 8, 12, 8),
            WrapContents = false,
            AutoSize = false
        };

        foreach (var (buttonLabel, action) in actions)
        {
            var button = new Button
            {
                Text = buttonLabel,
                AutoSize = false,
                Height = 32,
                Width = useVerticalButtons ? form.ClientSize.Width - 40 : 0,
                MinimumSize = useVerticalButtons ? new Size(form.ClientSize.Width - 40, 32) : new Size(96, 28),
                Margin = useVerticalButtons ? new Padding(0, 0, 0, 8) : new Padding(6, 0, 0, 0)
            };

            if (!useVerticalButtons)
                button.AutoSize = true;

            button.Click += (_, _) =>
            {
                if (!action())
                    return;

                resolved = true;
                form.Close();
            };
            buttonPanel.Controls.Add(button);
        }

        form.Controls.Add(buttonPanel);
        form.Controls.Add(label);
        form.FormClosed += (_, _) =>
        {
            if (!resolved)
                onClose?.Invoke();
        };

        form.ShowDialog();
    }
}
