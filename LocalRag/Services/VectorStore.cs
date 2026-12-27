using Npgsql;
using Pgvector;

namespace LocalRag.Services;

public record Chunk(string FileName, int Page, string Text, float[] Vector);
public record SearchResult(Chunk Chunk, float Score);

/// <summary>Stores chunks and their vectors in PostgreSQL, using the pgvector extension.</summary>
public class VectorStore(NpgsqlDataSource db)
{
    private readonly SemaphoreSlim _setupLock = new(1, 1);
    private bool _ready;

    // 768 is the size of a nomic-embed-text vector. Another embedding model may need another
    // number, and then the table has to be dropped and the PDFs added again.
    private const string Schema = """
        CREATE EXTENSION IF NOT EXISTS vector;

        CREATE TABLE IF NOT EXISTS chunks (
            id        bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            file_name text NOT NULL,
            page      int NOT NULL,
            content   text NOT NULL,
            embedding vector(768) NOT NULL
        );

        CREATE INDEX IF NOT EXISTS chunks_file_name ON chunks (file_name);

        -- HNSW finds near vectors without comparing every row.
        CREATE INDEX IF NOT EXISTS chunks_embedding ON chunks USING hnsw (embedding vector_cosine_ops);
        """;

    /// <summary>Returns null when the database is ready, otherwise a message saying what to fix.</summary>
    public async Task<string?> GetProblemAsync()
    {
        try
        {
            await using var connection = await OpenAsync();
            return null;
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
        {
            return $"Can't use the database. In the project folder, run: docker compose up -d  ({ex.Message})";
        }
    }

    public async Task<List<(string FileName, int Chunks)>> GetDocumentsAsync()
    {
        await using var connection = await OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT file_name, count(*) FROM chunks GROUP BY file_name ORDER BY file_name", connection);
        await using var reader = await command.ExecuteReaderAsync();

        var documents = new List<(string, int)>();
        while (await reader.ReadAsync())
            documents.Add((reader.GetString(0), (int)reader.GetInt64(1)));
        return documents;
    }

    /// <summary>Adds a document, replacing any earlier version with the same name.</summary>
    public async Task SaveAsync(string fileName, IReadOnlyList<Chunk> chunks)
    {
        await using var connection = await OpenAsync();
        // A transaction: either the whole document is replaced, or nothing changes.
        await using var transaction = await connection.BeginTransactionAsync();
        await using var batch = new NpgsqlBatch(connection, transaction);

        batch.BatchCommands.Add(DeleteCommand(fileName));
        foreach (var chunk in chunks)
        {
            batch.BatchCommands.Add(new NpgsqlBatchCommand(
                "INSERT INTO chunks (file_name, page, content, embedding) VALUES ($1, $2, $3, $4)")
            {
                Parameters =
                {
                    new() { Value = chunk.FileName },
                    new() { Value = chunk.Page },
                    new() { Value = chunk.Text },
                    new() { Value = new Vector(chunk.Vector) }
                }
            });
        }

        await batch.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }

    public async Task RemoveAsync(string fileName)
    {
        await using var connection = await OpenAsync();
        await using var batch = new NpgsqlBatch(connection);
        batch.BatchCommands.Add(DeleteCommand(fileName));
        await batch.ExecuteNonQueryAsync();
    }

    /// <summary>Finds the chunks whose meaning is closest to the question.</summary>
    public async Task<List<SearchResult>> SearchAsync(float[] query, int count)
    {
        await using var connection = await OpenAsync();
        // <=> is cosine distance: 0 means same direction. 1 - distance gives the similarity.
        await using var command = new NpgsqlCommand("""
            SELECT file_name, page, content, 1 - (embedding <=> $1)
            FROM chunks
            ORDER BY embedding <=> $1
            LIMIT $2
            """, connection)
        {
            Parameters = { new() { Value = new Vector(query) }, new() { Value = count } }
        };
        await using var reader = await command.ExecuteReaderAsync();

        var results = new List<SearchResult>();
        while (await reader.ReadAsync())
        {
            var chunk = new Chunk(reader.GetString(0), reader.GetInt32(1), reader.GetString(2), []);
            results.Add(new SearchResult(chunk, (float)reader.GetDouble(3)));
        }
        return results;
    }

    private static NpgsqlBatchCommand DeleteCommand(string fileName) =>
        new("DELETE FROM chunks WHERE file_name = $1") { Parameters = { new() { Value = fileName } } };

    /// <summary>Opens a connection, creating the table the first time.</summary>
    private async Task<NpgsqlConnection> OpenAsync()
    {
        if (!_ready)
        {
            await _setupLock.WaitAsync();
            try
            {
                if (!_ready)
                {
                    await using var setup = await db.OpenConnectionAsync();
                    await using var command = new NpgsqlCommand(Schema, setup);
                    await command.ExecuteNonQueryAsync();
                    await setup.ReloadTypesAsync(); // so Npgsql learns the new "vector" type
                    _ready = true;
                }
            }
            finally
            {
                _setupLock.Release();
            }
        }

        return await db.OpenConnectionAsync();
    }
}
