namespace MawMedia.Services.Abstractions;

// search works from a copy that has to be rebuilt after what it covers has changed
public interface ISearchRefresher
{
    // returns at once.  the copy is rebuilt a little later, once for however many ask meanwhile
    void Request();
}
