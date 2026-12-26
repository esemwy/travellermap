#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using Microsoft.Data.SqlClient;

namespace Maps.Database {
  internal sealed class SqlServerDialect : ISqlDialect {
    public string RandomOrder => "NEWID()";

    public string FormatDistinctTopQuery(string distinctFields, string allFields,
        string table, string where, string orderBy, int limit) =>
        $"SELECT DISTINCT TOP {limit} {distinctFields} FROM " +
        $"(SELECT TOP {limit} {allFields} FROM {table} WHERE {where} {orderBy}) AS TT";

    public string DropTableIfExists(string tableName) =>
        $"IF EXISTS(SELECT 1 FROM sys.objects WHERE OBJECT_ID = OBJECT_ID(N'{tableName}') " +
        $"AND type = (N'U')) DROP TABLE {tableName}";

    public string CreateIndex(string indexName, string tableName, string column) =>
        $"CREATE NONCLUSTERED INDEX {indexName} ON {tableName} ( {column} ASC )";

    public string CharType(int n) => $"nchar({n})";

    public string VarCharType(int n) => $"nvarchar({n})";

    public void BulkInsert(IDbConnection connection, string tableName,
        string[] columns, IEnumerable<object?[]> rows, int batchSize = 1000) {
      if (connection is not SqlConnection sqlConn)
        throw new InvalidOperationException("SqlServerDialect requires SqlConnection.");

      using var table = new DataTable();
      using var copy = new SqlBulkCopy(sqlConn) { DestinationTableName = tableName, BatchSize = batchSize, BulkCopyTimeout = 0 };
      foreach (string column in columns) {
        table.Columns.Add(column, typeof(object));
        copy.ColumnMappings.Add(column, column);
      }
      foreach (var row in rows)
        table.Rows.Add(row);
      copy.WriteToServer(table);
    }
  }

  internal sealed class SqlServerConnectionFactory : IDbConnectionFactory {
    private readonly string _connectionString;
    public ISqlDialect Dialect { get; } = new SqlServerDialect();

    public SqlServerConnectionFactory(string connectionString) {
      _connectionString = connectionString;
    }

    public IDbConnection CreateConnection() {
      var conn = new SqlConnection(_connectionString);
      conn.Open();
      return conn;
    }
  }
}
