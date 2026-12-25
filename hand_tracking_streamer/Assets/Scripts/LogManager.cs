using UnityEngine;
using System.Collections.Generic;

public class LogManager : MonoBehaviour
{
    public static LogManager Instance { get; private set; }

    private const int MaxMessages = 64;

    // Dictionary mapping a source name to its log messages
    private Dictionary<string, List<string>> logMessages = new Dictionary<string, List<string>>();

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }
        else
        {
            Destroy(gameObject);
        }
    }

    // Log a message to a specific source
    public void Log(string source, string message)
    {
        List<string> history = GetLogMessages(source);
        if (history.Count >= MaxMessages) history.RemoveAt(0);
        history.Add(message);
        Debug.Log($"[{source}] {message}");
    }

    // Get log messages for a specific source
    public List<string> GetLogMessages(string source)
    {
        if (logMessages.ContainsKey(source))
        {
            return logMessages[source];
        }
        return logMessages[source] = new List<string>(MaxMessages);
    }
}
