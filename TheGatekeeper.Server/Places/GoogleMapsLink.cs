using System.Collections.Frozen;
using System.Text.RegularExpressions;
using TheGateKeeper.Server.Entries;

namespace TheGateKeeper.Server.Places
{
    /// <summary>
    /// Finds and checks links to Google Maps. They are never opened here.
    /// </summary>
    internal static partial class GoogleMapsLink
    {
        /// <summary>
        /// The endings of the Google domains. A pattern such as google.* would also accept a domain of somebody else.
        /// </summary>
        private static readonly FrozenSet<string> s_endings = """
            com ad ae al am as at az ba be bf bg bi bj bs bt by ca cat cd cf cg ch ci cl cm cn cv cz de dj dk dm dz ee es fi fm fr ga ge gg
            gl gm gr gy hn hr ht hu ie im iq is it je jo kg ki kz la li lk lt lu lv md me mg mk ml mn mu mv mw ne nl no nr nu pl pn ps pt ro
            rs ru rw sc se sh si sk sm sn so sr st td tg tl tm tn to tt vu ws
            co.ao co.bw co.ck co.cr co.id co.il co.in co.jp co.ke co.kr co.ls co.ma co.mz co.nz co.th co.tz co.ug co.uk co.uz co.ve co.vi
            co.za co.zm co.zw
            com.af com.ag com.ar com.au com.bd com.bh com.bn com.bo com.br com.bz com.co com.cu com.cy com.do com.ec com.eg com.et com.fj
            com.gh com.gi com.gt com.hk com.jm com.kh com.kw com.lb com.ly com.mm com.mt com.mx com.my com.na com.ng com.ni com.np com.om
            com.pa com.pe com.pg com.ph com.pk com.pr com.py com.qa com.sa com.sb com.sg com.sl com.sv com.tj com.tr com.tw com.ua com.uy
            com.vc com.vn
            """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToFrozenSet(StringComparer.Ordinal);

        /// <summary>
        /// Reads the first Google Maps link of a text. The share dialog of Google Maps often puts the name and the
        /// address of the place in front of it.
        /// </summary>
        public static bool TryRead(string text, out string link)
        {
            if (IsMapsLink(text, out link))
            {
                return true;
            }
            foreach (Match match in Links().Matches(text))
            {
                // Punctuation of the sentence around the link. A bracket stays when it was opened in the link.
                var found = match.Value.TrimEnd('.', ',', ';', ':', '!', '?', '\'', '*', '_', ']', '}');
                if (IsMapsLink(found.Contains('(') ? found : found.TrimEnd(')', '.', ','), out link))
                {
                    return true;
                }
            }
            link = "";
            return false;
        }

        /// <summary>
        /// Looks at the address as it is stored, where /maps/../url has become /url.
        /// </summary>
        private static bool IsMapsLink(string text, out string link)
        {
            // A second link inside was pasted behind the first one. Nobody can tell where the first one ends.
            if (!EntryText.TryReadLink(text, out link) || link.LastIndexOf("https://", StringComparison.OrdinalIgnoreCase) > 0 || link.Contains("http://", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var uri = new Uri(link);
            var isMapsPath = uri.AbsolutePath == "/maps" || uri.AbsolutePath.StartsWith("/maps/", StringComparison.Ordinal);
            return uri.IsDefaultPort && uri.Host switch
            {
                "maps.app.goo.gl" => uri.AbsolutePath.Length > 1,
                "goo.gl" => uri.AbsolutePath.StartsWith("/maps/", StringComparison.Ordinal),
                var host when host.StartsWith("maps.google.", StringComparison.Ordinal) => s_endings.Contains(host["maps.google.".Length..]) && (isMapsPath || uri.AbsolutePath == "/"),
                var host when host.StartsWith("www.google.", StringComparison.Ordinal) => s_endings.Contains(host["www.google.".Length..]) && isMapsPath,
                var host when host.StartsWith("google.", StringComparison.Ordinal) => s_endings.Contains(host["google.".Length..]) && isMapsPath,
                _ => false,
            };
        }

        [GeneratedRegex("""https://[^\s<>"\u200B-\u200F\u202A-\u202E\u2060-\u2069\uFEFF]+""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex Links();
    }
}
