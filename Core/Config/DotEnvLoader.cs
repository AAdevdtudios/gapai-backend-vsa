namespace Core.Config;

public static class DotEnvLoader
{
  public static void Load(string contentRootPath)
  {
    var envPath = Path.Combine(contentRootPath, ".env");
    if (!File.Exists(envPath))
    {
      return;
    }

    foreach (var rawLine in File.ReadAllLines(envPath))
    {
      var line = rawLine.Trim();
      if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
      {
        continue;
      }

      var idx = line.IndexOf('=');
      if (idx <= 0)
      {
        continue;
      }

      var key = line[..idx].Trim();
      var value = line[(idx + 1)..].Trim();

      if (value.StartsWith('"') && value.EndsWith('"') && value.Length >= 2)
      {
        value = value[1..^1];
      }

      if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(key)))
      {
        Environment.SetEnvironmentVariable(key, value);
      }
    }
  }
}
