# Personal Microsoft 365 account connection

LifeLink uses one Composio **Microsoft 365** connection for a personal Microsoft account. The same linked account is used for compatible Microsoft Graph services rather than creating separate Outlook, OneDrive and Excel sign-ins.

## Connection flow

1. Open LifeLink Settings → Connectors → Microsoft.
2. Select **Add account**, then **Personal Microsoft account**.
3. Complete the Microsoft consumer sign-in and consent flow.
4. LifeLink stores one Composio connected account and uses it for all supported Microsoft 365 actions.

The Worker creates and caches a Composio-managed Microsoft 365 auth config with delegated scopes for the personal account. The connect request selects the Microsoft consumer identity issuer. No additional Entra client secret is required for LifeLink's current Composio-managed flow.

## Personal-account delegated permissions

The unified connection requests:
- `User.Read`
- `Mail.ReadWrite` and `Mail.Send`
- `Calendars.ReadWrite`
- `Contacts.ReadWrite`
- `Files.ReadWrite`
- `Tasks.ReadWrite`
- `Notes.ReadWrite`
- `offline_access`

These are delegated permissions for the signed-in account. The connection does not request application-wide tenant permissions.

## Intended personal service coverage

- Outlook Mail and Calendar
- Outlook Contacts
- OneDrive files and folders
- Excel workbooks stored in OneDrive
- Word and PowerPoint files stored in OneDrive
- OneNote notebooks, sections and pages
- Microsoft To Do tasks and lists

Availability of individual Graph operations still depends on the account type, Microsoft API support, Composio toolkit coverage and the user's Microsoft product entitlements. Excel workbook endpoints are not uniform: some operations explicitly support personal accounts while others (for example workbook recalculation) are documented as work/school-only. Microsoft documents delegated `Contacts.ReadWrite`, `Notes.Read` and `Notes.ReadWrite` as available for personal Microsoft accounts, and the OneNote Graph API supports personal or organisation accounts. The real consumer-account consent and operation flow still needs end-to-end validation against a connected personal account.

## AI Organizer context coverage

When the AI Organizer is enabled and a Microsoft 365 account is active, its slower contextual scan also:
- Reads up to 50 Outlook contacts, limited to display name, role, company and last-modified time. It does not copy contact email addresses, phone numbers or personal notes into the AI context.
- Reads a bounded set of OneNote notebook/section metadata and the content of up to 10 recently modified OneNote pages per deep scan. Page HTML is sanitised before being added as AI context.

This context is account-scoped and is not a local editable mirror. The AI Organizer can be disabled, or a Microsoft account can be deactivated in Connectors. A shared OAuth grant does not mean every service has a full local sync implementation.

LifeLink's continuous two-way mirror remains focused on **Outlook Calendar events and Microsoft To Do tasks**. Contacts and OneNote are context sources for the AI Organizer in this implementation; they are not silently represented as fully bidirectional local mirrors.

## Work/school-only services

Teams, SharePoint and Bookings are kept on the work/school connection path. Planner and other tenant/group-oriented features are also not included in the personal grant. LifeLink skips its Teams collector for the unified personal account rather than repeatedly requesting organisation-only resources.

## Cost and limits

The implementation uses the existing Composio-managed OAuth connection and does not require LifeLink to purchase a Microsoft 365 licence. Composio free-plan quotas and Microsoft service limits still apply, and access to a particular product may depend on the user's account entitlement.

## References

- [Composio Microsoft 365 toolkit](https://composio.dev/toolkits/microsoft_365)
- [Microsoft Graph permissions reference](https://learn.microsoft.com/en-us/graph/permissions-reference)
- [Microsoft Graph list notebooks (personal-account permissions)](https://learn.microsoft.com/en-us/graph/api/onenote-list-notebooks?view=graph-rest-1.0)
- [Microsoft Graph create contact (personal-account permissions)](https://learn.microsoft.com/en-us/graph/api/user-post-contacts?view=graph-rest-1.0)
- [Microsoft Graph To Do API](https://learn.microsoft.com/en-us/graph/api/resources/todo-overview?view=graph-rest-1.0)
- [Microsoft Graph OneNote API](https://learn.microsoft.com/en-us/graph/api/resources/onenote-api-overview?view=graph-rest-1.0)
