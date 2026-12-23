# Oyo Listing Identity & SMTP implementation

This bundle contains source files for the Oyo Listing .NET 10 API.

## 1. Copy the files

Copy the files into the matching paths in your solution. Replace your existing:
- `src/OyoListing.Api/Program.cs`
- `src/OyoListing.Api/Endpoints/AuthEndpoints.cs`

Add the other files at their listed paths.

Keep your existing `ApplicationDbContext`, `ApplicationUser`, `IdentitySeeder`,
`RegisterRequest`, `LoginRequest`, and `UserSummary`.

## 2. Add SMTP settings securely

Merge the `Email` section from `appsettings.Email.example.json` into your local
configuration. Do not commit real SMTP credentials.

For Gmail:
- Use `smtp.gmail.com`
- Use port `587`
- Enable SSL/TLS
- Use a Google App Password, not your normal Google account password.
- Keep the App Password in .NET User Secrets or environment variables.

Example User Secrets commands from the API project directory:

```powershell
dotnet user-secrets init
dotnet user-secrets set "Email:Host" "smtp.gmail.com"
dotnet user-secrets set "Email:Port" "587"
dotnet user-secrets set "Email:Username" "your-email@gmail.com"
dotnet user-secrets set "Email:Password" "YOUR-APP-PASSWORD"
dotnet user-secrets set "Email:FromEmail" "your-email@gmail.com"
dotnet user-secrets set "Email:FromName" "Oyo Listing"
dotnet user-secrets set "Email:EnableSsl" "true"
dotnet user-secrets set "Email:PublicBaseUrl" "https://localhost:YOUR_HTTPS_PORT"
dotnet user-secrets set "Email:FrontendBaseUrl" "https://your-frontend-domain"
```

Replace `YOUR_HTTPS_PORT` with the HTTPS port shown when you run the API.
`FrontendBaseUrl` must be the real frontend origin when its reset-password page exists.

## 3. Important behaviour

- Registration creates an unconfirmed account and sends a confirmation email.
- Login rejects accounts whose email has not been confirmed.
- The confirmation link calls the API GET endpoint.
- Forgot-password responses are generic to avoid revealing whether an email exists.
- The reset link points to `{FrontendBaseUrl}/reset-password`; the frontend must
  read `email` and `token` from the query string and POST them with `newPassword`
  to `/api/v1/auth/reset-password`.
- No user can choose their role through registration or profile update.
- `/logout-all` changes the Identity security stamp. Other cookies are rejected
  when Identity next validates their security stamp; this is not instantaneous
  server-side session storage.

## 4. Build and migration

No new database columns are introduced by these files, so a migration is not
required for this change.

From the solution root:

```powershell
dotnet build
dotnet run --project src/OyoListing.Api
```

Open the HTTPS Scalar URL printed/configured for your API.

## 5. Endpoints

| Method | Route | Purpose |
|---|---|---|
| POST | `/api/v1/auth/register` | Create account and send confirmation email |
| GET | `/api/v1/auth/confirm-email` | Confirm email using userId and token |
| POST | `/api/v1/auth/resend-confirmation` | Resend confirmation email |
| POST | `/api/v1/auth/login` | Sign in |
| POST | `/api/v1/auth/logout` | Sign out current session |
| POST | `/api/v1/auth/logout-all` | Rotate security stamp and sign out current session |
| GET | `/api/v1/auth/me` | Get current user |
| POST | `/api/v1/auth/forgot-password` | Request password reset |
| POST | `/api/v1/auth/reset-password` | Reset password using email token |
| POST | `/api/v1/auth/change-password` | Change password while authenticated |
| PUT | `/api/v1/auth/profile` | Update own profile |

## 6. Security work still required before production

This is the core Identity and SMTP workflow, not a complete production security audit.
Before production:
- Implement and enforce Cloudflare Turnstile verification. The current
  `RegisterRequest.TurnstileToken` is not validated by this bundle.
- Add antiforgery/CSRF protection for cookie-authenticated browser requests,
  with a token endpoint and frontend header handling.
- Restrict CORS to the exact frontend origin and use HTTPS.
- Configure a real public HTTPS URL and frontend reset-password URL.
- Add email delivery retries/outbox and structured audit events.
- Consider server-side session storage if immediate global session revocation is required.
- Add integration tests for verification, lockout, recovery, cookie behaviour,
  authorization, and account disablement.
- Configure Identity security-stamp validation interval deliberately.
