namespace SchoolLibrary.Application.DTOs.ResourceDTOs;

public sealed record EpubBookDto(string Title, IReadOnlyList<EpubChapterDto> Chapters);
public sealed record EpubChapterDto(string Title, string Html);
