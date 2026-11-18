using System.Text;

namespace SchetiSalesConvertor
{
    // The BMScety files are CRLF-terminated. The desktop writers used
    // StringBuilder.AppendLine, which appends Environment.NewLine — "\r\n" on
    // Windows but "\n" on the Linux container this build runs in. The five
    // output writers (OutputGenerator, PurchaseFileEmitter, ProtocolFileEmitter,
    // AiAccountingOutput, AiProtocolOutput) call AppendCrlf instead, which pins
    // the Windows bytes regardless of host OS. Diagnostic text elsewhere keeps
    // AppendLine — a line break in a message has no byte contract.
    public static class CrlfOutput
    {
        public const string Crlf = "\r\n";

        public static StringBuilder AppendCrlf(this StringBuilder sb, string value)
        {
            return sb.Append(value).Append(Crlf);
        }

        public static StringBuilder AppendCrlf(this StringBuilder sb)
        {
            return sb.Append(Crlf);
        }
    }
}
