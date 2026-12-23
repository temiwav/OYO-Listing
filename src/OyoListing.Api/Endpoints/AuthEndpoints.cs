using System.Text;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using OyoListing.Application.Identity.DTOs;
using OyoListing.Infrastructure.Email;
using OyoListing.Infrastructure.Identity;

namespace OyoListing.Api.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/v1/auth")
            .WithTags("Authentication & Authorization");

        // REGISTER: creates an unconfirmed account and emails a confirmation link.
        auth.MapPost("/register", async (
            RegisterRequest request,
            UserManager<ApplicationUser> userManager,
            IEmailSender emailSender,
            IConfiguration configuration) =>
        {
            if (string.IsNullOrWhiteSpace(request.FirstName) ||
                string.IsNullOrWhiteSpace(request.LastName) ||
                string.IsNullOrWhiteSpace(request.Email) ||
                string.IsNullOrWhiteSpace(request.Password))
            {
                return Results.BadRequest(new
                {
                    message = "First name, last name, email and password are required."
                });
            }

            var email = request.Email.Trim().ToLowerInvariant();

            if (await userManager.FindByEmailAsync(email) is not null)
            {
                return Results.BadRequest(new
                {
                    message = "Unable to create an account with those details."
                });
            }

            var user = new ApplicationUser
            {
                FirstName = request.FirstName.Trim(),
                LastName = request.LastName.Trim(),
                Email = email,
                UserName = email,
                PhoneNumber = string.IsNullOrWhiteSpace(request.PhoneNumber)
                    ? null
                    : request.PhoneNumber.Trim(),
                CreatedAt = DateTime.UtcNow,
                IsActive = true,
                EmailConfirmed = false
            };

            var createResult = await userManager.CreateAsync(user, request.Password);

            if (!createResult.Succeeded)
            {
                return Results.BadRequest(new
                {
                    message = "Registration failed. Check your details and password.",
                    errors = createResult.Errors.Select(e => e.Description)
                });
            }

            var roleResult = await userManager.AddToRoleAsync(user, "User");
            if (!roleResult.Succeeded)
            {
                await userManager.DeleteAsync(user);
                return Results.Problem(
                    title: "Registration failed",
                    detail: "Unable to complete account registration.",
                    statusCode: StatusCodes.Status500InternalServerError);
            }

            var token = await userManager.GenerateEmailConfirmationTokenAsync(user);
            var encodedToken = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

            var publicBaseUrl = configuration["Email:PublicBaseUrl"]?.TrimEnd('/');
            if (string.IsNullOrWhiteSpace(publicBaseUrl))
            {
                return Results.Problem(
                    title: "Email configuration error",
                    detail: "The email confirmation URL has not been configured.",
                    statusCode: StatusCodes.Status500InternalServerError);
            }

            var confirmationUrl =
                $"{publicBaseUrl}/api/v1/auth/confirm-email?userId={Uri.EscapeDataString(user.Id)}&token={Uri.EscapeDataString(encodedToken)}";

            var html = $"""
                <h2>Welcome to Oyo Listing</h2>
                <p>Hello {System.Net.WebUtility.HtmlEncode(user.FirstName)},</p>
                <p>Please confirm your email address by clicking the link below:</p>
                <p><a href="{confirmationUrl}">Confirm my email</a></p>
                <p>If you did not create this account, you can ignore this email.</p>
                """;

            try
            {
                await emailSender.SendAsync(email, "Confirm your Oyo Listing account", html);
            }
            catch
            {
                // Do not log SMTP credentials, confirmation tokens, or message contents.
                return Results.Problem(
                    title: "Unable to send confirmation email",
                    detail: "Your account was created, but the confirmation email could not be sent. Please use the resend confirmation endpoint.",
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            return Results.Accepted(value: new
            {
                message = "Registration received. Check your email to confirm your account."
            });
        })
        .AllowAnonymous()
        .RequireRateLimiting("auth")
        .WithName("Register")
        .WithSummary("Register a new account")
        .Produces(StatusCodes.Status202Accepted)
        .Produces(StatusCodes.Status400BadRequest);

        // CONFIRM EMAIL: token is single-use according to Identity token validation.
        auth.MapGet("/confirm-email", async (
            string userId,
            string token,
            UserManager<ApplicationUser> userManager) =>
        {
            if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(token))
                return Results.BadRequest(new { message = "The confirmation link is invalid." });

            var user = await userManager.FindByIdAsync(userId);
            if (user is null)
                return Results.BadRequest(new { message = "The confirmation link is invalid or expired." });

            try
            {
                var decodedToken = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token));
                var result = await userManager.ConfirmEmailAsync(user, decodedToken);

                return result.Succeeded
                    ? Results.Ok(new { message = "Your email has been confirmed. You can now log in." })
                    : Results.BadRequest(new { message = "The confirmation link is invalid or expired." });
            }
            catch (FormatException)
            {
                return Results.BadRequest(new { message = "The confirmation link is invalid or expired." });
            }
        })
        .AllowAnonymous()
        .RequireRateLimiting("auth")
        .WithName("ConfirmEmail")
        .WithSummary("Confirm an email address");

        // RESEND CONFIRMATION: always returns the same response to prevent email enumeration.
        auth.MapPost("/resend-confirmation", async (
            ForgotPasswordRequest request,
            UserManager<ApplicationUser> userManager,
            IEmailSender emailSender,
            IConfiguration configuration) =>
        {
            const string responseMessage =
                "If an account requires confirmation, a confirmation email will be sent.";

            var email = request.Email?.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(email))
                return Results.Ok(new { message = responseMessage });

            var user = await userManager.FindByEmailAsync(email);
            if (user is null || user.EmailConfirmed || !user.IsActive)
                return Results.Ok(new { message = responseMessage });

            var baseUrl = configuration["Email:PublicBaseUrl"]?.TrimEnd('/');
            if (string.IsNullOrWhiteSpace(baseUrl))
                return Results.Ok(new { message = responseMessage });

            var token = await userManager.GenerateEmailConfirmationTokenAsync(user);
            var encoded = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
            var url = $"{baseUrl}/api/v1/auth/confirm-email?userId={Uri.EscapeDataString(user.Id)}&token={Uri.EscapeDataString(encoded)}";

            try
            {
                var html = $"""
                    <h2>Confirm your Oyo Listing email</h2>
                    <p><a href="{url}">Confirm my email</a></p>
                    """;
                await emailSender.SendAsync(email, "Confirm your Oyo Listing account", html);
            }
            catch
            {
                // Keep the response generic.
            }

            return Results.Ok(new { message = responseMessage });
        })
        .AllowAnonymous()
        .RequireRateLimiting("auth")
        .WithName("ResendConfirmation")
        .WithSummary("Resend an email confirmation link");

        // LOGIN: confirmed and active accounts only.
        auth.MapPost("/login", async (
            LoginRequest request,
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager) =>
        {
            if (string.IsNullOrWhiteSpace(request.Email) ||
                string.IsNullOrWhiteSpace(request.Password))
                return Results.BadRequest(new { message = "Email and password are required." });

            var email = request.Email.Trim().ToLowerInvariant();
            var user = await userManager.FindByEmailAsync(email);

            if (user is null || !user.IsActive || !user.EmailConfirmed)
                return Results.Json(
                    new { message = "Invalid email or password, or the account is not ready to sign in." },
                    statusCode: StatusCodes.Status401Unauthorized);

            var result = await signInManager.PasswordSignInAsync(
                user, request.Password, request.RememberMe, lockoutOnFailure: true);

            if (!result.Succeeded)
                return Results.Json(
                    new { message = "Invalid email or password, or the account is locked." },
                    statusCode: StatusCodes.Status401Unauthorized);

            return Results.Ok(await BuildUserSummary(user, userManager));
        })
        .AllowAnonymous()
        .RequireRateLimiting("auth")
        .WithName("Login")
        .WithSummary("Login with email and password")
        .Produces<UserSummary>()
        .Produces(StatusCodes.Status401Unauthorized);

        // LOGOUT: ends the current cookie session.
        auth.MapPost("/logout", async (SignInManager<ApplicationUser> signInManager) =>
        {
            await signInManager.SignOutAsync();
            return Results.Ok(new { message = "You have been logged out successfully." });
        })
        .RequireAuthorization()
        .WithName("Logout")
        .WithSummary("Logout the current user");

        // LOGOUT ALL: rotates the security stamp, invalidating other sessions
        // when Identity next validates their security stamp.
        auth.MapPost("/logout-all", async (
            ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager) =>
        {
            var user = await userManager.GetUserAsync(principal);
            if (user is null || !user.IsActive)
                return Results.Unauthorized();

            await userManager.UpdateSecurityStampAsync(user);
            await signInManager.SignOutAsync();

            return Results.Ok(new
            {
                message = "You have been signed out. Other sessions will be invalidated when their cookies are next validated."
            });
        })
        .RequireAuthorization()
        .WithName("LogoutAll")
        .WithSummary("Sign out and invalidate other sessions");

        // CURRENT USER.
        auth.MapGet("/me", async (
            ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager) =>
        {
            var user = await userManager.GetUserAsync(principal);
            if (user is null || !user.IsActive)
                return Results.Unauthorized();

            return Results.Ok(await BuildUserSummary(user, userManager));
        })
        .RequireAuthorization()
        .WithName("GetCurrentUser")
        .WithSummary("Get the currently authenticated user");

        // FORGOT PASSWORD: never reveals whether the email exists.
        auth.MapPost("/forgot-password", async (
            ForgotPasswordRequest request,
            UserManager<ApplicationUser> userManager,
            IEmailSender emailSender,
            IConfiguration configuration) =>
        {
            const string message =
                "If an active, confirmed account matches that email, password-reset instructions will be sent.";

            var email = request.Email?.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(email))
                return Results.Ok(new { message });

            var user = await userManager.FindByEmailAsync(email);
            if (user is null || !user.IsActive || !user.EmailConfirmed)
                return Results.Ok(new { message });

            var frontendBaseUrl = configuration["Email:FrontendBaseUrl"]?.TrimEnd('/');
            if (string.IsNullOrWhiteSpace(frontendBaseUrl))
                return Results.Ok(new { message });

            var token = await userManager.GeneratePasswordResetTokenAsync(user);
            var encoded = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
            var resetUrl =
                $"{frontendBaseUrl}/reset-password?email={Uri.EscapeDataString(email)}&token={Uri.EscapeDataString(encoded)}";

            try
            {
                var html = $"""
                    <h2>Reset your Oyo Listing password</h2>
                    <p>We received a request to reset your password.</p>
                    <p><a href="{resetUrl}">Reset my password</a></p>
                    <p>If you did not request this, ignore this email.</p>
                    """;
                await emailSender.SendAsync(email, "Reset your Oyo Listing password", html);
            }
            catch
            {
                // Do not reveal delivery status or account existence to the caller.
            }

            return Results.Ok(new { message });
        })
        .AllowAnonymous()
        .RequireRateLimiting("auth")
        .WithName("ForgotPassword")
        .WithSummary("Request a password-reset email");

        // RESET PASSWORD: frontend posts the email, token and new password.
        auth.MapPost("/reset-password", async (
            ResetPasswordRequest request,
            UserManager<ApplicationUser> userManager) =>
        {
            if (string.IsNullOrWhiteSpace(request.Email) ||
                string.IsNullOrWhiteSpace(request.Token) ||
                string.IsNullOrWhiteSpace(request.NewPassword))
                return Results.BadRequest(new { message = "Email, token and new password are required." });

            var email = request.Email.Trim().ToLowerInvariant();
            var user = await userManager.FindByEmailAsync(email);

            if (user is null || !user.IsActive || !user.EmailConfirmed)
                return Results.BadRequest(new { message = "The password-reset link is invalid or expired." });

            try
            {
                var decoded = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(request.Token));
                var result = await userManager.ResetPasswordAsync(user, decoded, request.NewPassword);

                if (!result.Succeeded)
                    return Results.BadRequest(new
                    {
                        message = "Unable to reset the password. The link may be invalid or the password may not meet the requirements.",
                        errors = result.Errors.Select(e => e.Description)
                    });

                await userManager.UpdateSecurityStampAsync(user);
                return Results.Ok(new { message = "Your password has been reset. Please log in again." });
            }
            catch (FormatException)
            {
                return Results.BadRequest(new { message = "The password-reset link is invalid or expired." });
            }
        })
        .AllowAnonymous()
        .RequireRateLimiting("auth")
        .WithName("ResetPassword")
        .WithSummary("Reset a password using an emailed token");

        // CHANGE PASSWORD: authenticated user must supply current password.
        auth.MapPost("/change-password", async (
            ChangePasswordRequest request,
            ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager) =>
        {
            var user = await userManager.GetUserAsync(principal);
            if (user is null || !user.IsActive)
                return Results.Unauthorized();

            var result = await userManager.ChangePasswordAsync(
                user, request.CurrentPassword, request.NewPassword);

            if (!result.Succeeded)
                return Results.BadRequest(new
                {
                    message = "Unable to change password. Check your current password and new password requirements.",
                    errors = result.Errors.Select(e => e.Description)
                });

            await signInManager.RefreshSignInAsync(user);
            return Results.Ok(new { message = "Your password has been changed successfully." });
        })
        .RequireAuthorization()
        .WithName("ChangePassword")
        .WithSummary("Change the authenticated user's password");

        // UPDATE PROFILE: cannot change email, user ID, active status or roles here.
        auth.MapPut("/profile", async (
            UpdateProfileRequest request,
            ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager) =>
        {
            var user = await userManager.GetUserAsync(principal);
            if (user is null || !user.IsActive)
                return Results.Unauthorized();

            if (string.IsNullOrWhiteSpace(request.FirstName) ||
                string.IsNullOrWhiteSpace(request.LastName))
                return Results.BadRequest(new { message = "First name and last name are required." });

            user.FirstName = request.FirstName.Trim();
            user.LastName = request.LastName.Trim();
            user.UpdatedAt = DateTime.UtcNow;

            var updateResult = await userManager.UpdateAsync(user);
            if (!updateResult.Succeeded)
                return Results.BadRequest(new
                {
                    message = "Unable to update profile.",
                    errors = updateResult.Errors.Select(e => e.Description)
                });

            var phoneResult = await userManager.SetPhoneNumberAsync(
                user,
                string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim());

            if (!phoneResult.Succeeded)
                return Results.BadRequest(new { message = "Profile updated, but phone number could not be updated." });

            return Results.Ok(await BuildUserSummary(user, userManager));
        })
        .RequireAuthorization()
        .WithName("UpdateProfile")
        .WithSummary("Update the authenticated user's profile");
    }

    private static async Task<UserSummary> BuildUserSummary(
        ApplicationUser user,
        UserManager<ApplicationUser> userManager)
    {
        var roles = await userManager.GetRolesAsync(user);

        return new UserSummary
        {
            Id = user.Id,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Email = user.Email ?? string.Empty,
            PhoneNumber = user.PhoneNumber,
            Roles = roles,
            IsActive = user.IsActive
        };
    }
}
