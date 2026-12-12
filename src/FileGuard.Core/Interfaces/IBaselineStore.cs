using FileGuard.Core.Models;

namespace FileGuard.Core.Interfaces;

/// <summary>
/// The contract for keeping the baseline between runs of the program.
/// The rest of FileGuard only knows that a baseline can be saved and loaded; that it is stored as a JSON file
/// is a detail of the implementation (JsonBaselineStore). LoadAsync returns null when nothing has been saved yet,
/// and throws InvalidDataException when the saved baseline is damaged or from an unsupported version.
/// Location is the place where the baseline is kept, shown to the user in messages.
/// </summary>
public interface IBaselineStore
{
    string Location { get; }

    Task<Baseline?> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(Baseline baseline, CancellationToken cancellationToken = default);
}
