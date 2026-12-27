using NodaTime;

namespace MawMedia.Services.Models;

// one row of media.get_user_state, with the permissions beside it.
//
// properties rather than a positional record: dapper can not pass an array to a
// constructor, and would need one for exactly the columns returned - so a column added
// by a schema deploy would have locked everybody out until the api caught up.
sealed class UserStateRecord
{
    public required string ExternalId { get; set; }
    public Instant? ExternalProfileLastUpdated { get; set; }
    public Guid? UserId { get; set; }
    public Instant? UserLastUpdated { get; set; }
    public bool IsAdmin { get; set; }
    public required string[] Permissions { get; set; }
}
