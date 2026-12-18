package com.skyarc.unity;

import android.app.Activity;
import android.os.CancellationSignal;
import androidx.credentials.ClearCredentialStateRequest;
import androidx.credentials.Credential;
import androidx.credentials.CredentialManager;
import androidx.credentials.CredentialManagerCallback;
import androidx.credentials.CustomCredential;
import androidx.credentials.GetCredentialRequest;
import androidx.credentials.GetCredentialResponse;
import androidx.credentials.exceptions.ClearCredentialException;
import androidx.credentials.exceptions.GetCredentialCancellationException;
import androidx.credentials.exceptions.GetCredentialException;
import com.google.android.libraries.identity.googleid.GetSignInWithGoogleOption;
import com.google.android.libraries.identity.googleid.GoogleIdTokenCredential;
import com.unity3d.player.UnityPlayer;
import java.util.concurrent.Executor;

// Окно входа Google (Credential Manager). Ответ — UnitySendMessage(объект, "OnGoogle", "ok:<токен>" | "err:cancel" | "err:native").
public final class SkyArcGoogle {
  public static void signIn(final Activity activity, final String target, String clientId) {
    try {
      GetCredentialRequest req = new GetCredentialRequest.Builder().addCredentialOption(new GetSignInWithGoogleOption.Builder(clientId).build()).build();
      Executor ui = activity::runOnUiThread;
      CredentialManager.create(activity).getCredentialAsync(activity, req, new CancellationSignal(), ui, new CredentialManagerCallback<GetCredentialResponse, GetCredentialException>() {
        @Override public void onResult(GetCredentialResponse r) {
          try {
            Credential c = r.getCredential();
            if (c instanceof CustomCredential && c.getType().equals(GoogleIdTokenCredential.TYPE_GOOGLE_ID_TOKEN_CREDENTIAL)) {
              send(target, "ok:" + GoogleIdTokenCredential.createFrom(c.getData()).getIdToken());
              return;
            }
          } catch (Exception e) { /* ниже — ошибка */ }
          send(target, "err:native");
        }
        @Override public void onError(GetCredentialException e) { send(target, e instanceof GetCredentialCancellationException ? "err:cancel" : "err:native"); }
      });
    } catch (Throwable e) { send(target, "err:native"); }
  }
  public static void signOut(Activity activity) {
    try {
      Executor ui = activity::runOnUiThread;
      CredentialManager.create(activity).clearCredentialStateAsync(new ClearCredentialStateRequest(), new CancellationSignal(), ui,
        new CredentialManagerCallback<Void, ClearCredentialException>() {
          @Override public void onResult(Void v) { }
          @Override public void onError(ClearCredentialException e) { }
        });
    } catch (Throwable e) { /* входа не было */ }
  }
  private static void send(String target, String msg) { UnityPlayer.UnitySendMessage(target, "OnGoogle", msg); }
}
