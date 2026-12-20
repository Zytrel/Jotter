package app.jotter.cloud

import android.content.Context
import android.content.Intent
import android.content.IntentSender
import app.jotter.core.DriveApi
import com.google.android.gms.auth.api.identity.AuthorizationRequest
import com.google.android.gms.auth.api.identity.Identity
import com.google.android.gms.common.api.Scope
import kotlinx.coroutines.tasks.await

sealed interface AuthResult {
    /** Access granted; the token is short-lived (about an hour) and never stored. */
    data class Token(val accessToken: String) : AuthResult
    /** The user has to pick an account and approve once: launch this with an IntentSender request. */
    data class Consent(val intentSender: IntentSender) : AuthResult
}

/**
 * "Sign in with Google" for Drive through Google Play services (Authorization API). There is no client secret and no
 * refresh token in the app: Play services keeps the grant and hands out access tokens. The OAuth client is found by the
 * app's package name and signing certificate (registered once in the Google Cloud Console).
 */
object GoogleAuthorizer {
    private val request = AuthorizationRequest.builder().setRequestedScopes(listOf(Scope(DriveApi.SCOPE))).build()

    suspend fun authorize(context: Context): AuthResult {
        val result = Identity.getAuthorizationClient(context).authorize(request).await()
        val pending = result.pendingIntent
        return if (result.hasResolution() && pending != null) AuthResult.Consent(pending.intentSender)
        else AuthResult.Token(result.accessToken ?: error("Google returned no access token"))
    }

    /** The token from the consent screen's result. */
    fun tokenFrom(context: Context, data: Intent?): String =
        Identity.getAuthorizationClient(context).getAuthorizationResultFromIntent(data).accessToken ?: error("Google returned no access token")
}
