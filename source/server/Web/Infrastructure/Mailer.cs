using System;
using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Text;
using System.Threading.Tasks;
using SchetiSalesConvertor.Web.Auth;

namespace SchetiSalesConvertor.Web.Infrastructure
{
    // Outgoing e-mail: „Забравена парола?“, the admin's „Изпрати връзката по
    // имейл“, the expiry reminder. OFF until the installation configures an SMTP
    // server — then everything that would e-mail falls back to the admin
    // (requests on the dashboard, links the admin copies). Configured by
    // environment variables only (.env), never in the database:
    //
    //   SCHETI_SMTP_HOST      smtp.example.com            (required)
    //   SCHETI_SMTP_FROM      "Scheti <no-reply@firm.bg>" (required)
    //   SCHETI_SMTP_PORT      587 (default)
    //   SCHETI_SMTP_USER / SCHETI_SMTP_PASSWORD   when the server wants a login
    //   SCHETI_SMTP_SECURITY  starttls (default) | none
    //   SCHETI_SMTP_REPLY_TO  where answers go (default: the support address)
    //   SCHETI_OFFICE_EMAIL   gets a notice of every new registration (empty = none)
    //
    // System.Net.Mail speaks STARTTLS (port 587) but not implicit TLS (port
    // 465) — docs/HANDOFF.md says how to switch to MailKit if the provider
    // only offers 465.
    //
    // Sending happens off the request: the API pipeline serves one request at a
    // time, and a slow mail server must not stall everybody. A failure is
    // written to the activity log (kind „Грешка“) for the admin.
    public static class Mailer
    {
        private static string Env(string name) => (Environment.GetEnvironmentVariable(name) ?? "").Trim();

        public static string Host => Env("SCHETI_SMTP_HOST");
        public static string From => Env("SCHETI_SMTP_FROM");

        public static int Port
        {
            get
            {
                int p;
                return int.TryParse(Env("SCHETI_SMTP_PORT"), NumberStyles.Integer, CultureInfo.InvariantCulture, out p) && p > 0 && p < 65536 ? p : 587;
            }
        }

        public static bool StartTls => !string.Equals(Env("SCHETI_SMTP_SECURITY"), "none", StringComparison.OrdinalIgnoreCase);

        public static bool Configured => Host.Length > 0 && From.Length > 0;

        // For the admin's settings page (never the password).
        public static object Status()
        {
            return new
            {
                configured = Configured,
                host = Host,
                port = Port,
                from = From,
                security = StartTls ? "STARTTLS" : "без криптиране",
                login = Env("SCHETI_SMTP_USER").Length > 0,
            };
        }

        public static void Queue(string to, string subject, string body, string what, UserRecord about)
        {
            if (!Configured || string.IsNullOrWhiteSpace(to)) return;
            _ = Task.Run(() =>
            {
                try
                {
                    Send(to, subject, body);
                }
                catch (Exception ex)
                {
                    try
                    {
                        Activity.Log(ActivityKinds.Error, about?.Id, about?.Username ?? "", "", "имейл не е изпратен · " + what,
                                     to + " — " + ex.Message, 500, 0, "");
                    }
                    catch
                    {
                        // the activity log itself is down — nothing more to do
                    }
                }
            });
        }

        // Synchronous, for the admin's test e-mail only (short timeout).
        public static void Send(string to, string subject, string body)
        {
            if (!Configured) throw new ApiException("Изпращането на имейли не е настроено (SCHETI_SMTP_HOST / SCHETI_SMTP_FROM).", "Имейли");
            using (var msg = new MailMessage())
            {
                msg.From = new MailAddress(From);
                msg.To.Add(new MailAddress(to));
                string replyTo = Env("SCHETI_SMTP_REPLY_TO");
                msg.ReplyToList.Add(new MailAddress(replyTo.Length > 0 ? replyTo : Site.SiteInfo.SupportEmail));
                msg.Subject = subject;
                msg.SubjectEncoding = Encoding.UTF8;
                msg.Body = body;
                msg.BodyEncoding = Encoding.UTF8;
                msg.IsBodyHtml = false;

                using (var smtp = new SmtpClient(Host, Port))
                {
                    smtp.EnableSsl = StartTls;
                    smtp.Timeout = 15000;
                    smtp.DeliveryMethod = SmtpDeliveryMethod.Network;
                    string user = Env("SCHETI_SMTP_USER");
                    if (user.Length > 0)
                        smtp.Credentials = new NetworkCredential(user, Environment.GetEnvironmentVariable("SCHETI_SMTP_PASSWORD") ?? "");
                    else
                        smtp.UseDefaultCredentials = false;
                    smtp.Send(msg);
                }
            }
        }
    }
}
