# Managed Microsoft and Google Workspace account compatibility

## Microsoft

LifeLink keeps the existing Microsoft personal and Microsoft 365 work/school connection types.

- **Personal Microsoft** uses the consumer identity authority and the existing Outlook toolkit/scopes.
- **Family-managed Microsoft child accounts** use that same consumer identity authority and Outlook toolkit, but receive a distinct LifeLink account label. Microsoft Family Safety restrictions and parental consent remain provider-controlled.
- **Work/school Microsoft accounts** use the organisational Entra authority and the existing Microsoft 365 toolkit. Each employee connects their own account; tenant admin consent, Conditional Access, app assignment, service licensing and delegated permissions remain controlled by that organisation.

No existing connected account is migrated or deleted by this change. A new sign-in creates a separate connection.

## Google Workspace work/school accounts

Google personal connections continue using the existing Composio-managed Google Super auth config. Workspace sign-in has a separate path because a Workspace administrator may block Composio's shared OAuth application or the scopes it requests.

To enable the Workspace path:

1. In Google Cloud, configure an OAuth application for LifeLink. Enable the Google APIs required by the Google Super actions LifeLink uses, and configure the app audience appropriately. For use across organisations, an External audience and Google's required verification for sensitive/restricted scopes may be necessary.
2. In Composio, create a **Google Super** auth config using **OAuth 2.0 → Your Own Credentials** with that Google OAuth client.
3. Register Composio's callback URI exactly as shown in the Composio auth config. For the current Google Super custom auth-config flow, use `https://backend.composio.dev/api/v1/auth-apps/add` if that is the URI shown by the config.
4. Ensure the requested scopes are enabled and approved for that OAuth client. A Workspace administrator may still need to mark the app trusted/allowed or grant user consent in the Admin console.
5. Copy the resulting `ac_...` auth config ID and add it to the Cloudflare Worker as the secret `COMPOSIO_GOOGLE_WORKSPACE_AUTH_CONFIG_ID`.
6. Deploy the Worker. In LifeLink, choose **Google → Work or school** to create a Workspace connection.

If the secret is not configured, LifeLink returns an actionable setup error instead of silently sending Workspace users through the personal/managed OAuth path. Existing Google personal connections and existing connected accounts remain untouched.

## Important limitations

- Code cannot override a Microsoft Entra tenant's admin-consent policy, Conditional Access, account assignment, licensing or user permissions.
- Code cannot override Google Workspace app-access controls, OAuth verification requirements, or a Workspace administrator's consent policy.
- Family-managed accounts must be authorised by the provider's normal child-account/guardian consent process. LifeLink must not bypass parental controls.
- A successful OAuth connection only grants the scopes the user and organisation actually approved; unavailable services should be shown as permission/tenant restrictions rather than treated as a broken account.
