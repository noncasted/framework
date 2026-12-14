namespace Global.Publisher
{
    public interface IClipboardCopy
    {
        // Copies text to the system clipboard. Call from a user gesture on the web.
        void Copy(string text);
    }
}
