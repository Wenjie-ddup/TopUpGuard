namespace TopUpGuard.Localization
{
    public interface ILocalizer
    {
        string Language { get; }
        string T(string key);
        string F(string key, params object[] args);
        void ApplyPreference(string preference);
    }
}
