namespace HktReview.IO;

public sealed class HintFormatException : Exception
{
    public HintFormatException(string column, string message)
        : base(message)
    {
        Column = column;
    }

    public string Column { get; }
}
