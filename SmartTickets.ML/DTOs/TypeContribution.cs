namespace SmartTickets.ML.DTOs
{
    /// <summary>
    /// Intermediate DTO used by the Business Rules Engine.
    /// </summary>
    public class TypeContribution
    {
        public string Type { get; set; } = string.Empty;
        public string Family { get; set; } = string.Empty;
        public double Percentage { get; set; }
        public string[]? TopFeatures { get; set; }
    }
}