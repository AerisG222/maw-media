namespace MawMedia.Jobs.LocationCorrection;

public interface ILocationFixer
{
    Task FixAsync(CancellationToken stoppingToken);
}
