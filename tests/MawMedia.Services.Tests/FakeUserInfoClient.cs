using MawMedia.Models;
using MawMedia.Services.Abstractions;

namespace MawMedia.Services.Tests;

public class FakeUserInfoClient
    : IUserInfoClient
{
    readonly UserInfo _userInfo;

    public FakeUserInfoClient(UserInfo? userInfo = null)
    {
        _userInfo = userInfo ?? new UserInfo();
    }

    public Task<UserInfo?> QueryUserInfo(CancellationToken token = default)
    {
        return Task.FromResult((UserInfo?)_userInfo);
    }
}
