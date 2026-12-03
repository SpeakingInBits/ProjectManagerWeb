using System.ComponentModel.DataAnnotations;

namespace ProjectManagerWeb.Data;

/// <summary>
/// A top-level grouping of projects, such as Software, Car or Home.
/// </summary>
public class Area
{
    public int Id { get; set; }

    [Required, StringLength(100)]
    public string Name { get; set; } = "";

    public int SortOrder { get; set; }

    public List<Project> Projects { get; set; } = [];
}
