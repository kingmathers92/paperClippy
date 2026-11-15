using System.Text.Json.Serialization;

namespace PaperClippy.Core.Todos;

/// <summary>How important a task is. The numeric values are stored in the database; never renumber them.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TodoPriority
{
    Low = 0,
    Normal = 1,
    High = 2,
    Urgent = 3,
}
