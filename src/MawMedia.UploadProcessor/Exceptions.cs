namespace MawMedia.UploadProcessor;

// the api has given the task to somebody else, or it is no more.  there is nothing left to do
sealed class ClaimOverException() : Exception("The claim is over");

// the api makes files another way than this was built to
sealed class SettingsVersionException(string message) : Exception(message);

// nothing that can be shown, however often it is tried.  its file is deleted, so never for anything that could be
// down to this program or the machine it runs on
sealed class UnusableFileException(string message) : Exception(message);
