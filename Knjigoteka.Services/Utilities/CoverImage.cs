using Knjigoteka.Model.Entities;
using SkiaSharp;

namespace Knjigoteka.Services.Utilities
{
    /// <summary>A cover is judged by what is in the file, never by its name or what the sender calls it.</summary>
    public static class CoverImage
    {
        private const int MaxBytes = 2 * 1024 * 1024;
        private const int MaxSide = 4000; // a small file can unpack into a huge picture
        private const string Rule =
            "The cover must be a JPEG, PNG or WebP picture of at most 2 MB and 4000 pixels on each side.";

        public static BookCover From(byte[] file)
        {
            if (file.Length > MaxBytes)
                throw new RefusedException(Rule);

            using var data = SKData.CreateCopy(file);
            using var codec = SKCodec.Create(data) ?? throw new RefusedException(Rule);
            var type = codec.EncodedFormat switch
            {
                SKEncodedImageFormat.Jpeg => "image/jpeg",
                SKEncodedImageFormat.Png => "image/png",
                SKEncodedImageFormat.Webp => "image/webp",
                _ => throw new RefusedException(Rule),
            };
            if (codec.Info.Width > MaxSide || codec.Info.Height > MaxSide)
                throw new RefusedException(Rule);

            // A file can start like a picture and then be cut short or be something else, so all of it is decoded.
            using var pixels = new SKBitmap(codec.Info);
            if (codec.GetPixels(codec.Info, pixels.GetPixels()) != SKCodecResult.Success)
                throw new RefusedException(Rule);

            return new BookCover { Image = file, ContentType = type };
        }
    }
}
