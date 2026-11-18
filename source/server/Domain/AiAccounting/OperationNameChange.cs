using System.Collections.Generic;

namespace SchetiSalesConvertor.AiAccounting
{
    // One entry in the "list of changes" the operations editor shows: a document
    // whose operation NAME has been overridden by the user. This is a read-only
    // VIEW over the documents (the authoritative override state lives on
    // AiAccountingDocument.OperationNameOverride and self-heals across Recompute);
    // it is rebuilt from the batch whenever the editor needs to display or persist
    // the current set of changes, so there is no second source of truth to keep in
    // sync.
    public sealed class OperationNameChange
    {
        public AiAccountingDocument Document { get; }
        public string DocumentIndex => Document.DocumentIndex;
        public string DocNumber => AiAccParse.Norm(Document.DocNumber);
        public string Counterparty => AiAccParse.Norm(Document.CounterpartyName);
        public string OriginalName => Document.ResolvedOperationName;
        public string NewName => Document.OperationNameOverride;

        public OperationNameChange(AiAccountingDocument document)
        {
            Document = document;
        }

        // Current set of overrides across a batch, in document order.
        public static List<OperationNameChange> CollectFrom(AiAccountingBatch batch)
        {
            var list = new List<OperationNameChange>();
            if (batch == null) return list;
            foreach (var d in batch.Documents)
                if (d.HasOperationOverride)
                    list.Add(new OperationNameChange(d));
            return list;
        }
    }
}
