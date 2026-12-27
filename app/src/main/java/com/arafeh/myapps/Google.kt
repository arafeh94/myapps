package com.arafeh.myapps

import android.app.Activity
import android.util.Log
import androidx.credentials.CredentialManager
import androidx.credentials.CustomCredential
import androidx.credentials.GetCredentialRequest
import androidx.credentials.exceptions.GetCredentialCancellationException
import androidx.credentials.exceptions.GetCredentialException
import androidx.credentials.exceptions.GetCredentialProviderConfigurationException
import androidx.credentials.exceptions.NoCredentialException
import com.google.android.libraries.identity.googleid.GetSignInWithGoogleOption
import com.google.android.libraries.identity.googleid.GoogleIdTokenCredential
import java.io.IOException

object Google {
    /** Shows the phone's own list of Google accounts. Gives Google's signed answer for our server, or null when the person closed it. */
    suspend fun ask(from: Activity, nonce: String): String? {
        if (StandIn.used) return StandIn.token(nonce)
        val option = GetSignInWithGoogleOption.Builder(BuildConfig.GOOGLE).setNonce(nonce).build()
        return try {
            val c = CredentialManager.create(from).getCredential(from, GetCredentialRequest.Builder().addCredentialOption(option).build()).credential
            if (c !is CustomCredential || c.type != GoogleIdTokenCredential.TYPE_GOOGLE_ID_TOKEN_CREDENTIAL) throw IOException("Unexpected answer: ${c.type}")
            GoogleIdTokenCredential.createFrom(c.data).idToken
        } catch (e: GetCredentialException) {
            Log.w("MyApps", "Google sign-in: ${e.type}", e)
            when (e) {
                is GetCredentialCancellationException -> null
                is NoCredentialException -> throw Refused("Add a Google account in this phone's settings, then try again.", "no-account")
                is GetCredentialProviderConfigurationException -> throw Refused("Signing in needs Google Play services on this phone.", "no-google")
                else -> throw Refused("Google sign-in didn't work. Try again.", "google")
            }
        }
    }
}
