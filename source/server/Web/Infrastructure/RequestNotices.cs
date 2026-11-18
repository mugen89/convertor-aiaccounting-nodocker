using System.Collections.Generic;
using System.Threading;

namespace SchetiSalesConvertor.Web.Infrastructure
{
    // One message the engine (or an endpoint) wants the user to read — the web
    // counterpart of a MessageBox. Level drives the dialog's colour.
    public sealed class Notice
    {
        public const string Info = "info";
        public const string Warning = "warning";
        public const string Error = "error";

        public string Level { get; }
        public string Title { get; }
        public string Text { get; }

        public Notice(string level, string title, string text)
        {
            Level = level;
            Title = title;
            Text = text;
        }
    }

    // Notices raised while one API request runs. The middleware opens the list
    // before the endpoint executes; anything the engine "shows" is appended to
    // that same list object (never reassigned, so it is visible to the caller
    // across awaits) and the endpoint returns it with the response.
    public static class RequestNotices
    {
        private static readonly AsyncLocal<List<Notice>> Current = new AsyncLocal<List<Notice>>();

        public static void Begin()
        {
            Current.Value = new List<Notice>();
        }

        public static void Add(Notice notice)
        {
            var list = Current.Value;
            if (list == null)
            {
                list = new List<Notice>();
                Current.Value = list;
            }
            list.Add(notice);
        }

        public static void Info(string title, string text) => Add(new Notice(Notice.Info, title, text));
        public static void Warning(string title, string text) => Add(new Notice(Notice.Warning, title, text));
        public static void Error(string title, string text) => Add(new Notice(Notice.Error, title, text));

        // Takes everything raised so far and empties the list.
        public static List<Notice> Drain()
        {
            var list = Current.Value;
            if (list == null || list.Count == 0) return new List<Notice>();
            var copy = new List<Notice>(list);
            list.Clear();
            return copy;
        }
    }
}
