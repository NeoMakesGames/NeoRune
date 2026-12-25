namespace NeoRune
{
    /// <summary>NeoCat's versioned local API frames. These stay inside one game process; they are not network packets.</summary>
    [NeoRuneExperimental("It is internal plumbing for NeoCat and the SDK, not meant for mods.")]
    public static class NeoCatWire
    {
        public const string Requests = "neocat.v1.request";
        public const string Events = "neocat.v1.event";
        public static string Frame(string mod, string op, string from, string key, string value) =>
            "1\n" + Escape(mod) + "\n" + Escape(op) + "\n" + Escape(from) + "\n" + Escape(key) + "\n" + Escape(value);
        public static string Escape(string text) => text.Replace("\\", "\\\\").Replace("\n", "\\n");
        public static string Decode(string text)
        {
            var result = "";
            for (int i = 0; i < text.Length; i++)
            {
                var c = text.Substring(i, 1);
                if (c == "\\" && i + 1 < text.Length)
                {
                    i++;
                    var next = text.Substring(i, 1);
                    result += next == "n" ? "\n" : next == "\\" ? "\\" : "\\" + next;
                }
                else result += c;
            }
            return result;
        }
    }
}
