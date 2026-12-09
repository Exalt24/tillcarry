namespace Tillcarry.Api.Domain;

public sealed record PageMeta(int CurrentPage, int PerPage, int Total, int LastPage);

public sealed record Page<T>(IReadOnlyList<T> Data, PageMeta Meta)
{
    public static Page<T> Of(IReadOnlyList<T> rows, int page, int perPage, int total) =>
        new(rows, new PageMeta(page, perPage, total, Math.Max(1, (int)Math.Ceiling(total / (double)perPage))));
}
