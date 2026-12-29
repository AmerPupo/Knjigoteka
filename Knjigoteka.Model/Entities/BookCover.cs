namespace Knjigoteka.Model.Entities
{
    /// <summary>A book's picture. It lives in the book's row but is read only when asked for by name.</summary>
    public class BookCover
    {
        public int BookId { get; set; }
        public byte[] Image { get; set; } = null!;
        // Missing on covers saved before the type was read from the file.
        public string? ContentType { get; set; }
    }
}
