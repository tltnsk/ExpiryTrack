using ExpiryTrack.Api.Models;

namespace ExpiryTrack.Api.Services;

// what UserService returns to the controller
// the controller checks the fields and returns the right HTTP response
public class UserResult
{
    // the created or changed user
    public User? User { get; set; }
    // the user with this id doesn't exist (404)
    public bool NotFound { get; set; }
    // the data is not valid
    public string? Error { get; set; }
    // the data is valid, but it clashes with what is already in the database,
    // e.g. the email is taken or the department already has a manager (409)
    public string? Conflict { get; set; }
}