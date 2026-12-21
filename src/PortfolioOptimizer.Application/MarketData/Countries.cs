namespace PortfolioOptimizer.Application.MarketData;

/// <summary>
/// ISO 3166-1 alpha-2 codes with English short names (AMIR-80): the app runs with invariant globalization, so
/// <c>RegionInfo</c> knows no countries. Used to check the country of an exchange added at run time and to name it.
/// </summary>
public static class Countries
{
    private const string Table =
        "AD:Andorra|AE:United Arab Emirates|AF:Afghanistan|AG:Antigua and Barbuda|AL:Albania|AM:Armenia|AO:Angola|AR:Argentina|AT:Austria|" +
        "AU:Australia|AZ:Azerbaijan|BA:Bosnia and Herzegovina|BB:Barbados|BD:Bangladesh|BE:Belgium|BF:Burkina Faso|BG:Bulgaria|BH:Bahrain|" +
        "BI:Burundi|BJ:Benin|BM:Bermuda|BN:Brunei|BO:Bolivia|BR:Brazil|BS:Bahamas|BT:Bhutan|BW:Botswana|BY:Belarus|BZ:Belize|CA:Canada|" +
        "CD:Democratic Republic of the Congo|CF:Central African Republic|CG:Republic of the Congo|CH:Switzerland|CI:Côte d'Ivoire|CL:Chile|" +
        "CM:Cameroon|CN:China|CO:Colombia|CR:Costa Rica|CU:Cuba|CV:Cabo Verde|CY:Cyprus|CZ:Czechia|DE:Germany|DJ:Djibouti|DK:Denmark|" +
        "DM:Dominica|DO:Dominican Republic|DZ:Algeria|EC:Ecuador|EE:Estonia|EG:Egypt|ER:Eritrea|ES:Spain|ET:Ethiopia|FI:Finland|FJ:Fiji|" +
        "FR:France|GA:Gabon|GB:United Kingdom|GD:Grenada|GE:Georgia|GG:Guernsey|GH:Ghana|GI:Gibraltar|GM:Gambia|GN:Guinea|GQ:Equatorial Guinea|" +
        "GR:Greece|GT:Guatemala|GW:Guinea-Bissau|GY:Guyana|HK:Hong Kong|HN:Honduras|HR:Croatia|HT:Haiti|HU:Hungary|ID:Indonesia|IE:Ireland|" +
        "IL:Israel|IM:Isle of Man|IN:India|IQ:Iraq|IR:Iran|IS:Iceland|IT:Italy|JE:Jersey|JM:Jamaica|JO:Jordan|JP:Japan|KE:Kenya|KG:Kyrgyzstan|" +
        "KH:Cambodia|KM:Comoros|KN:Saint Kitts and Nevis|KR:South Korea|KW:Kuwait|KY:Cayman Islands|KZ:Kazakhstan|LA:Laos|LB:Lebanon|" +
        "LC:Saint Lucia|LI:Liechtenstein|LK:Sri Lanka|LR:Liberia|LS:Lesotho|LT:Lithuania|LU:Luxembourg|LV:Latvia|LY:Libya|MA:Morocco|MC:Monaco|" +
        "MD:Moldova|ME:Montenegro|MG:Madagascar|MK:North Macedonia|ML:Mali|MM:Myanmar|MN:Mongolia|MO:Macao|MR:Mauritania|MT:Malta|MU:Mauritius|" +
        "MV:Maldives|MW:Malawi|MX:Mexico|MY:Malaysia|MZ:Mozambique|NA:Namibia|NE:Niger|NG:Nigeria|NI:Nicaragua|NL:Netherlands|NO:Norway|" +
        "NP:Nepal|NZ:New Zealand|OM:Oman|PA:Panama|PE:Peru|PG:Papua New Guinea|PH:Philippines|PK:Pakistan|PL:Poland|PR:Puerto Rico|" +
        "PS:Palestine|PT:Portugal|PY:Paraguay|QA:Qatar|RO:Romania|RS:Serbia|RU:Russia|RW:Rwanda|SA:Saudi Arabia|SB:Solomon Islands|" +
        "SC:Seychelles|SD:Sudan|SE:Sweden|SG:Singapore|SI:Slovenia|SK:Slovakia|SL:Sierra Leone|SM:San Marino|SN:Senegal|SO:Somalia|SR:Suriname|" +
        "SV:El Salvador|SY:Syria|SZ:Eswatini|TG:Togo|TH:Thailand|TJ:Tajikistan|TM:Turkmenistan|TN:Tunisia|TR:Türkiye|TT:Trinidad and Tobago|" +
        "TW:Taiwan|TZ:Tanzania|UA:Ukraine|UG:Uganda|US:United States|UY:Uruguay|UZ:Uzbekistan|VE:Venezuela|VN:Vietnam|ZA:South Africa|" +
        "ZM:Zambia|ZW:Zimbabwe";

    private static readonly IReadOnlyDictionary<string, string> Names =
        Table.Split('|').Select(e => e.Split(':', 2)).ToDictionary(p => p[0], p => p[1], StringComparer.Ordinal);

    /// <summary>The English short name of an ISO 3166-1 alpha-2 code, or null when the code is not in the table.</summary>
    public static string? NameOf(string code) => Names.GetValueOrDefault(code.ToUpperInvariant());
}
