# Personal Microsoft 365 account setup

LifeLink uses one Composio **Microsoft 365** connection for a personal Microsoft account. The same linked account can expose the consumer-supported Microsoft Graph services granted in the one consent screen; LifeLink does not create separate Outlook, OneDrive and Excel sign-ins.

## One-time developer setup

Personal Microsoft accounts need an OAuth app registration that explicitly accepts consumer identities. This is separate from the user signing into LifeLink.

1. In Microsoft Entra, create an app registration.
2. Under **Supported account types**, select **Personal Microsoft accounts only**. The app is used by LifeLink's personal-account route, which sends the consumer identity authority.
3. Add a **Web** redirect URI:
   `https://backend.composio.dev/api/v1/auth-apps/add`
4. Create a client secret and record its value securely. Set a reminder to rotate it before it expires.
5. Under **API permissions → Microsoft Graph → Delegated permissions**, add:
   - `User.Read`
   - `Mail.ReadWrite`
   - `Mail.Send`
   - `Calendars.ReadWrite`
   - `Contacts.ReadWrite`
   - `Files.ReadWrite`
   - `Tasks.ReadWrite`
   - `Notes.ReadWrite`
6. In the production Cloudflare Worker, add these secrets:
   - `MICROSOFT_365_CLIENT_ID` — the app registration's Application (client) ID.
   - `MICROSOFT_365_CLIENT_SECRET` — the secret **value**, not its identifier.
   - `MICROSOFT_365_REDIRECT_URI` — optional; defaults to the redirect URI above.
7. Deploy the Worker. LifeLink creates and caches the corresponding Composio custom Microsoft 365 auth config automatically when the first personal account is added.

Do not put the client secret in `index.html`, source control, or a user-facing setting. Keep it only in the Worker secret store. Existing work/school connections continue to use their current Composio-managed auth configuration.

## Personal-account coverage

The unified personal grant is intended for:

- Outlook Mail and Calendar
- Outlook Contacts
- OneDrive files and folders
- Excel workbooks stored in OneDrive
- Word and PowerPoint files stored in OneDrive
- OneNote notebooks, sections and pages
- Microsoft To Do tasks and lists

The current LifeLink continuous two-way mirror remains focused on **Outlook Calendar events and Microsoft To Do tasks**. Other Microsoft 365 services are available to the connector/AI workflows where their APIs and account entitlements permit; they are not silently represented as full local bidirectional mirrors.

## Account-type limitations

Microsoft documents Teams, SharePoint and Bookings APIs as requiring a work or school account; personal Microsoft accounts are not supported for those services. Planner and other tenant/group-oriented functions are also not included in the personal grant. Keep those features behind the work/school account path.

Access is delegated and limited to the signed-in personal account. No application-wide tenant permissions are requested. The app registration and delegated OAuth approach do not require LifeLink to purchase a Microsoft 365 licence, but access to a specific Microsoft product can still depend on the user's Microsoft account entitlement. Composio free-plan usage quotas and Microsoft service limits still apply; this implementation does not silently opt into a paid service.

## References

- [Composio: Connect Microsoft 365 using your own OAuth app](https://composio.dev/auth/microsoft-365)
- [Microsoft Graph permissions reference](https://learn.microsoft.com/en-us/graph/permissions-reference)
- [Microsoft Graph To Do API](https://learn.microsoft.com/en-us/graph/api/resources/todo-overview?view=graph-rest-1.0)
- [Microsoft Graph OneNote API](https://learn.microsoft.com/en-us/graph/api/resources/onenote-api-overview?view=graph-rest-1.0)
