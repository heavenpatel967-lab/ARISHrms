namespace ARISHrms.Web
{
    /// <summary>Home-screen icon and manifest (kept in code - no static files to copy around).</summary>
    public static class WebAssets
    {
        public const string Manifest = @"{
  ""name"": ""ARIS HRMS"",
  ""short_name"": ""ARIS HRMS"",
  ""start_url"": ""/"",
  ""display"": ""standalone"",
  ""background_color"": ""#0F172A"",
  ""theme_color"": ""#0F172A"",
  ""icons"": [ { ""src"": ""/icon.svg"", ""sizes"": ""any"", ""type"": ""image/svg+xml"", ""purpose"": ""any"" } ]
}";

        public const string IconSvg =
            "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 512 512'>" +
            "<rect width='512' height='512' rx='96' fill='#0F172A'/>" +
            "<text x='256' y='330' font-family='Arial, Helvetica, sans-serif' font-size='210' font-weight='700' " +
            "text-anchor='middle' fill='#38BDF8'>AR</text></svg>";
    }
}
