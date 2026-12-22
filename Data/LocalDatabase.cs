using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;
using StreamerHub.Models;

namespace StreamerHub.Data;

public class LocalDatabase
{
    private readonly string _connectionString;

    public LocalDatabase()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var folder = Path.Combine(appData, "StreamerHub");
        Directory.CreateDirectory(folder);

        var dbPath = Path.Combine(folder, "streamer_hub.db");
        _connectionString = $"Data Source={dbPath}";

        InitializeDatabase();
    }

    private void InitializeDatabase()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS StreamPresets (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                PresetName TEXT NOT NULL,
                StreamTitle TEXT NOT NULL,
                GameCategory TEXT NOT NULL,
                Description TEXT,
                ThumbnailPath TEXT
            );

            CREATE TABLE IF NOT EXISTS AppSettings (
                Key TEXT PRIMARY KEY,
                Value TEXT
            );
            """;
        cmd.ExecuteNonQuery();
    }

    public List<StreamPreset> GetAllPresets()
    {
        var list = new List<StreamPreset>();
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, PresetName, StreamTitle, GameCategory, Description, ThumbnailPath FROM StreamPresets ORDER BY Id DESC;";

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new StreamPreset
            {
                Id = reader.GetInt32(0),
                PresetName = reader.GetString(1),
                StreamTitle = reader.GetString(2),
                GameCategory = reader.GetString(3),
                Description = reader.IsDBNull(4) ? "" : reader.GetString(4),
                ThumbnailPath = reader.IsDBNull(5) ? "" : reader.GetString(5)
            });
        }
        return list;
    }

    public void SavePreset(StreamPreset preset)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        var cmd = conn.CreateCommand();
        if (preset.Id == 0)
        {
            cmd.CommandText = """
                INSERT INTO StreamPresets (PresetName, StreamTitle, GameCategory, Description, ThumbnailPath)
                VALUES ($name, $title, $game, $desc, $thumb);
                """;
        }
        else
        {
            cmd.CommandText = """
                UPDATE StreamPresets
                SET PresetName = $name, StreamTitle = $title, GameCategory = $game, Description = $desc, ThumbnailPath = $thumb
                WHERE Id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", preset.Id);
        }

        cmd.Parameters.AddWithValue("$name", preset.PresetName);
        cmd.Parameters.AddWithValue("$title", preset.StreamTitle);
        cmd.Parameters.AddWithValue("$game", preset.GameCategory);
        cmd.Parameters.AddWithValue("$desc", preset.Description);
        cmd.Parameters.AddWithValue("$thumb", preset.ThumbnailPath);
        cmd.ExecuteNonQuery();
    }

    public void DeletePreset(int id)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM StreamPresets WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public string GetSetting(string key)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Value FROM AppSettings WHERE Key = $key;";
        cmd.Parameters.AddWithValue("$key", key);
        var result = cmd.ExecuteScalar();
        return result?.ToString() ?? string.Empty;
    }

    public void SaveSetting(string key, string value)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO AppSettings (Key, Value) VALUES ($key, $val)
            ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
            """;
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$val", value);
        cmd.ExecuteNonQuery();
    }
}
