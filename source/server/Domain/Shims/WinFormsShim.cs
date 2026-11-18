using System.Collections.Generic;
using SchetiSalesConvertor.Web.Infrastructure;

// The conversion engine was written for WinForms and reports the outcome of an
// import (diagnostics, "the file is open in Excel", "ДДС № fell back to ЕИК")
// through MessageBox.Show calls buried inside the importers. Rather than edit
// every importer — and risk drifting from the desktop build — this shim keeps
// the call sites verbatim and turns each message into a notice on the current
// request. The API returns them with the response and the browser shows them
// the way the desktop showed the dialog.
//
// Only OK-style boxes appear in the engine code; a question box would need a
// real round trip, so asking one here is a programming error and is reported
// as such rather than silently answered.
namespace System.Windows.Forms
{
    public enum MessageBoxButtons { OK, OKCancel, AbortRetryIgnore, YesNoCancel, YesNo, RetryCancel }

    public enum MessageBoxIcon
    {
        None = 0,
        Hand = 16, Stop = 16, Error = 16,
        Question = 32,
        Exclamation = 48, Warning = 48,
        Asterisk = 64, Information = 64,
    }

    public enum MessageBoxDefaultButton { Button1 = 0, Button2 = 256, Button3 = 512 }

    public enum DialogResult { None, OK, Cancel, Abort, Retry, Ignore, Yes, No }

    public static class MessageBox
    {
        public static DialogResult Show(string text)
            => Show(text, string.Empty, MessageBoxButtons.OK, MessageBoxIcon.None);

        public static DialogResult Show(string text, string caption)
            => Show(text, caption, MessageBoxButtons.OK, MessageBoxIcon.None);

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons)
            => Show(text, caption, buttons, MessageBoxIcon.None);

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons,
                                        MessageBoxIcon icon, MessageBoxDefaultButton defaultButton)
            => Show(text, caption, buttons, icon);

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons,
                                        MessageBoxIcon icon)
        {
            if (buttons != MessageBoxButtons.OK)
                throw new InvalidOperationException(
                    "Engine code asked a question through MessageBox — that needs an API round trip: " + caption);

            string level;
            switch (icon)
            {
                case MessageBoxIcon.Error: level = Notice.Error; break;
                case MessageBoxIcon.Warning: level = Notice.Warning; break;
                default: level = Notice.Info; break;
            }

            RequestNotices.Add(new Notice(level, caption ?? string.Empty, text ?? string.Empty));
            return DialogResult.OK;
        }
    }
}
