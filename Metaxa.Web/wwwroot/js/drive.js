// Sign-in for Google Drive (Google Identity Services, token flow). Only the access token is obtained here; the Drive
// calls are in Services/GoogleDrive.cs. Google's script must come from Google and is loaded on the first use only.
let loading = null;

function loadScript() {
    return loading ??= new Promise((resolve, reject) => {
        const script = document.createElement("script");
        script.src = "https://accounts.google.com/gsi/client";
        script.async = true;
        script.onload = resolve;
        script.onerror = () => {
            loading = null;                   // the next click tries again
            script.remove();
            reject(new Error("offline"));
        };
        document.head.append(script);
    });
}

/**
 * Opens Google's sign-in (a popup, so call it from a click). Resolves to [token, seconds it is valid, error code]; the
 * code is null when a token came.
 */
export async function requestToken(clientId, scope, chooseAccount) {
    try {
        await loadScript();
    } catch {
        return [null, null, "offline"];
    }
    return await new Promise(resolve => {
        const oauth2 = window.google.accounts.oauth2;
        oauth2.initTokenClient({
            client_id: clientId,
            scope,
            callback: r => resolve(
                r.error ? [null, null, r.error]
                : !oauth2.hasGrantedAllScopes(r, scope) ? [null, null, "access_denied"]
                : [r.access_token, String(r.expires_in), null]),
            error_callback: e => resolve([null, null, e.type ?? "unknown"]),
        }).requestAccessToken({ prompt: chooseAccount ? "select_account" : "" });
    });
}
