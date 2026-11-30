using LeagueBackend.Models;

namespace LeagueBackend.Services.UserService
{
    public interface IUserService
    {
        Task<ServiceResult<string>> GetPuuidAsync(string gameName, string tagLine);
    }
}
