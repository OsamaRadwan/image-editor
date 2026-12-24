using System.Globalization;
using System.Resources;

namespace Editor.Core;

public static partial class S
{
    static readonly ResourceManager Catalog=new("Editor.Resources.Strings",typeof(S).Assembly);
    static volatile CultureInfo culture=CultureInfo.InvariantCulture;
    public static void Use(string language)=>culture=language=="ar"?
        CultureInfo.GetCultureInfo("ar"):CultureInfo.InvariantCulture;
    public static string Get(string key)=>Catalog.GetString(key,culture)??throw new MissingManifestResourceException(key);
}
