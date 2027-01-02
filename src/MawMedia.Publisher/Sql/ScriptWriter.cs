using System.Runtime.InteropServices;

namespace MawMedia.Publisher.Sql;

sealed class ScriptWriter
{
    public async Task WriteRunnerScript(string scriptFile, string sqlFile)
    {
        if (File.Exists(scriptFile))
        {
            File.Move(scriptFile, $"{scriptFile}.old");
        }

        StreamWriter? writer = null;

        try
        {
            writer = new StreamWriter(scriptFile);

            await writer.WriteLineAsync(
                """
                #!/bin/bash

                POD=pod-maw-media

                if [ "$1" = "dev" ]; then
                    ENVPGDATA=~/maw-media/dev/pg-secrets
                else
                    ENVPGDATA=~/maw-media/pg-secrets
                fi

                """);

            await WriteRunScript(writer, sqlFile);
        }
        finally
        {
            if (writer != null)
            {
                await writer.FlushAsync();
                writer.Close();
                await writer.DisposeAsync();

                if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                {
                    var currMode = File.GetUnixFileMode(scriptFile);
                    var newMode = currMode | UnixFileMode.UserExecute;

                    File.SetUnixFileMode(scriptFile, newMode);
                }
            }
        }
    }

    async Task WriteRunScript(StreamWriter writer, string filename)
    {
        var containerDir = "/scripts";
        var file = Path.Combine(containerDir, Path.GetFileName(filename));

        await writer.WriteLineAsync(
            $$"""
            podman run --rm \
                --restart no \
                --replace \
                --pod "${POD}" \
                --name pg_import \
                --security-opt label=disable \
                --env "POSTGRES_PASSWORD_FILE=/secrets/psql-postgres" \
                --volume "./:{{containerDir}}:ro" \
                --volume "${ENVPGDATA}:/secrets:ro" \
                docker.io/library/postgres:18-trixie \
                    psql \
                    --host localhost \
                    --port 5432 \
                    --username postgres \
                    --dbname maw_media \
                    --set ON_ERROR_STOP=1 \
                    --file "{{file}}"
            """);

        await writer.WriteLineAsync();
    }
}
