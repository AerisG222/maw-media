namespace MawMedia.Services.Abstractions;

// keeps the token of a view only link so that only the api can read it back
public interface IShareLinkProtector
{
    byte[] Protect(string linkToken);

    // null when the key it was made with is gone, or it was changed
    string? Unprotect(byte[] protectedToken);
}
