namespace SchoolLibrary.Api.Configuration;

public sealed class ReverseProxySettings
{
    public const string SectionName = "ReverseProxy";
    public bool Enabled { get; set; }
    public bool TrustAllProxies { get; set; }
    public string[] KnownProxies { get; set; } = [];
}
