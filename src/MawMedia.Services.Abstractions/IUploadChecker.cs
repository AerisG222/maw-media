namespace MawMedia.Services.Abstractions;

// hashes files that have arrived, in the background
public interface IUploadChecker
{
    void Request();
}
