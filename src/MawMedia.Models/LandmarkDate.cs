using NodaTime;

namespace MawMedia.Models;

// a date as wikidata knows it: the day, and how much of it is meant (9 = year,
// 10 = month, 11 = day; lower is coarser).  a year-precise date is stored as its
// first of january, as wikidata itself does with a zero month and day.
public sealed record LandmarkDate(
    LocalDate Date,
    short Precision
);
