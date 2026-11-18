using System;
using System.Collections.Generic;

namespace SchetiSalesConvertor
{
    // A bounded undo stack over GridClipboard's write journal.
    //
    // WHAT COUNTS AS A STEP
    // ---------------------
    // One user action. A paste that rewrote 400 cells is ONE step, and so is
    // typing a single ЕИК — because that is how the person doing it counts.
    // An undo that peeled a bulk paste off one cell at a time would need 400
    // keystrokes to undo one.
    //
    // WHY BOUNDED
    // -----------
    // Every step holds the previous value of each cell it touched, plus a
    // reference to the row object. Keeping them forever would pin whole
    // imports in memory after they have been replaced, so the stack keeps a
    // few and drops the oldest. Anything older than that is what the 💾
    // checkpoints are for — they are on disk and survive a restart, which no
    // in-memory stack does.
    public sealed class GridUndoStack
    {
        // Three was asked for and three is about right: it covers "that was
        // wrong, and so were the two before it" without pretending to be a
        // general history.
        public const int DefaultDepth = 3;

        public sealed class Step
        {
            public string What;
            public List<GridClipboard.UndoEntry> Entries;
        }

        private readonly int _depth;
        private readonly List<Step> _steps = new List<Step>();   // oldest first

        public GridUndoStack() : this(DefaultDepth) { }

        public GridUndoStack(int depth)
        {
            _depth = depth < 1 ? 1 : depth;
        }

        public int Depth { get { return _depth; } }
        public int Count { get { return _steps.Count; } }
        public bool IsEmpty { get { return _steps.Count == 0; } }

        /// What the next Ctrl+Z would undo, or null.
        public string NextLabel
        {
            get { return _steps.Count == 0 ? null : _steps[_steps.Count - 1].What; }
        }

        public void Push(string what, List<GridClipboard.UndoEntry> entries)
        {
            if (entries == null || entries.Count == 0) return;

            _steps.Add(new Step { What = what, Entries = entries });
            while (_steps.Count > _depth) _steps.RemoveAt(0);
        }

        // Records a single cell the user edited in place. Consecutive edits
        // are separate steps: unlike a paste, each one was a separate act.
        public void PushCell(string what, object row, string property, string oldValue)
        {
            if (row == null || string.IsNullOrEmpty(property)) return;

            Push(what, new List<GridClipboard.UndoEntry>
            {
                new GridClipboard.UndoEntry
                {
                    Row = row,
                    Property = property,
                    OldValue = oldValue ?? string.Empty
                }
            });
        }

        public Step Pop()
        {
            if (_steps.Count == 0) return null;
            var top = _steps[_steps.Count - 1];
            _steps.RemoveAt(_steps.Count - 1);
            return top;
        }

        // Called when the bound collection is REPLACED — an import, or a
        // checkpoint restore. The steps still reference the old row objects,
        // so applying one would quietly mutate rows that are no longer on the
        // grid and appear to do nothing.
        public void Clear()
        {
            _steps.Clear();
        }
    }
}
