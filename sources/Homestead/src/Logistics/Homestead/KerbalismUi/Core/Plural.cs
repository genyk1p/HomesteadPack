namespace Homestead.KerbalismUi.Core
{
    /// <summary>The plural form of a count, as the localization keys of a word are named: 1 («1 слот», «21 слот»),
    /// 2 («2 слота», «34 слота»), 5 («0 слотов», «5 слотов», «11 слотов»). Russian rules; English uses 1 for one and 5 otherwise
    /// (its keys of forms 2 and 5 carry the same word). Pure: compiled into Homestead.Tests too.</summary>
    public static class Plural
    {
        public static int Ru(long n)
        {
            n = n < 0 ? -n : n;
            long d = n % 10, h = n % 100;
            if (d == 1 && h != 11) return 1;
            if (d >= 2 && d <= 4 && (h < 12 || h > 14)) return 2;
            return 5;
        }

        public static int En(long n) => n == 1 || n == -1 ? 1 : 5;
    }
}
