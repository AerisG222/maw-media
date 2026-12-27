using MawMedia.Services.Abstractions;

namespace MawMedia.Services.Tests;

sealed class FakeSearchRefresher
    : ISearchRefresher
{
    public int Requests { get; private set; }

    public void Request() => Requests++;
}
