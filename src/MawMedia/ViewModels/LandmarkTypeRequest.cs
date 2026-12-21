namespace MawMedia.ViewModels;

// true hides the type, false shows it whatever the deny list says, null hands
// it back to the deny list
public sealed record LandmarkTypeRequest(
    bool? Hidden
);
