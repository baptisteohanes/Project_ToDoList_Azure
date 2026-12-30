using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace TodoApi.Data;

public interface IFileStore
{
    Task SaveAsync(string path, Stream content, string contentType);

    Task<Stream?> OpenAsync(string path);

    Task DeleteAsync(string path);
}

public sealed class BlobFileStore(BlobContainerClient container) : IFileStore
{
    public Task SaveAsync(string path, Stream content, string contentType) =>
        container.GetBlobClient(path).UploadAsync(content, new BlobHttpHeaders { ContentType = contentType });

    public async Task<Stream?> OpenAsync(string path)
    {
        try
        {
            return await container.GetBlobClient(path).OpenReadAsync();
        }
        catch (RequestFailedException e) when (e.Status == 404)
        {
            return null;
        }
    }

    public Task DeleteAsync(string path) => container.GetBlobClient(path).DeleteIfExistsAsync();
}
