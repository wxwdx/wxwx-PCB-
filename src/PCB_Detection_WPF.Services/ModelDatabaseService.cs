using System.Data.SQLite;
using System.IO;

namespace PCB_Detection_WPF.Services
{
    public class ModelDatabaseService
    {
        private readonly string _dbPath;

        public ModelDatabaseService()
        {
            string appDataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCB_Detection");
            Directory.CreateDirectory(appDataPath);
            _dbPath = Path.Combine(appDataPath, "models.db");
            InitializeDatabase();
        }

        private void InitializeDatabase()
        {
            if (!File.Exists(_dbPath))
            {
                SQLiteConnection.CreateFile(_dbPath);
                using (var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;"))
                {
                    conn.Open();
                    string createTable = @"
                        CREATE TABLE IF NOT EXISTS Models (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            Name TEXT NOT NULL,
                            Path TEXT NOT NULL,
                            CreatedAt TEXT NOT NULL,
                            ModelType TEXT NOT NULL,
                            Accuracy REAL,
                            IsActive INTEGER DEFAULT 0
                        );";
                    using (var cmd = new SQLiteCommand(createTable, conn))
                    {
                        cmd.ExecuteNonQuery();
                    }
                }
            }
        }

        public void AddModel(string name, string path, string modelType, double? accuracy = null)
        {
            using (var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;"))
            {
                conn.Open();
                string insert = @"
                    INSERT INTO Models (Name, Path, CreatedAt, ModelType, Accuracy, IsActive)
                    VALUES (@Name, @Path, @CreatedAt, @ModelType, @Accuracy, 1);";
                using (var cmd = new SQLiteCommand(insert, conn))
                {
                    cmd.Parameters.AddWithValue("@Name", name);
                    cmd.Parameters.AddWithValue("@Path", path);
                    cmd.Parameters.AddWithValue("@CreatedAt", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                    cmd.Parameters.AddWithValue("@ModelType", modelType);
                    cmd.Parameters.AddWithValue("@Accuracy", accuracy ?? 0);
                    cmd.ExecuteNonQuery();
                }
                
                using (var cmd = new SQLiteCommand("SELECT LAST_INSERT_ROWID();", conn))
                {
                    long lastId = (long)cmd.ExecuteScalar();
                    SetModelAsActive(lastId);
                }
            }
        }

        public List<ModelInfo> GetAllModels()
        {
            var models = new List<ModelInfo>();
            using (var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;"))
            {
                conn.Open();
                string select = "SELECT * FROM Models ORDER BY CreatedAt DESC;";
                using (var cmd = new SQLiteCommand(select, conn))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        models.Add(new ModelInfo
                        {
                            Id = reader.GetInt32(0),
                            Name = reader.GetString(1),
                            Path = reader.GetString(2),
                            CreatedAt = reader.GetString(3),
                            ModelType = reader.GetString(4),
                            Accuracy = reader.GetDouble(5),
                            IsActive = reader.GetInt32(6) == 1
                        });
                    }
                }
            }
            return models;
        }

        public ModelInfo GetActiveModel()
        {
            using (var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;"))
            {
                conn.Open();
                string select = "SELECT * FROM Models WHERE IsActive = 1 ORDER BY CreatedAt DESC LIMIT 1;";
                using (var cmd = new SQLiteCommand(select, conn))
                using (var reader = cmd.ExecuteReader())
                {
                    if (reader.Read())
                    {
                        return new ModelInfo
                        {
                            Id = reader.GetInt32(0),
                            Name = reader.GetString(1),
                            Path = reader.GetString(2),
                            CreatedAt = reader.GetString(3),
                            ModelType = reader.GetString(4),
                            Accuracy = reader.GetDouble(5),
                            IsActive = true
                        };
                    }
                }
            }
            return null;
        }

        public void SetModelAsActive(long modelId)
        {
            using (var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;"))
            {
                conn.Open();
                string updateAll = "UPDATE Models SET IsActive = 0;";
                using (var cmd = new SQLiteCommand(updateAll, conn))
                {
                    cmd.ExecuteNonQuery();
                }
                
                string updateActive = "UPDATE Models SET IsActive = 1 WHERE Id = @Id;";
                using (var cmd = new SQLiteCommand(updateActive, conn))
                {
                    cmd.Parameters.AddWithValue("@Id", modelId);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public void DeleteModel(long modelId)
        {
            using (var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;"))
            {
                conn.Open();
                string delete = "DELETE FROM Models WHERE Id = @Id;";
                using (var cmd = new SQLiteCommand(delete, conn))
                {
                    cmd.Parameters.AddWithValue("@Id", modelId);
                    cmd.ExecuteNonQuery();
                }
            }
        }
    }

    public class ModelInfo
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string Path { get; set; }
        public string CreatedAt { get; set; }
        public string ModelType { get; set; }
        public double Accuracy { get; set; }
        public bool IsActive { get; set; }
    }
}