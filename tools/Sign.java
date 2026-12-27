import java.nio.file.Files;
import java.nio.file.Path;
import java.security.KeyStore;
import java.security.MessageDigest;
import java.security.PrivateKey;
import java.security.Signature;
import java.util.Base64;
import java.util.HexFormat;

/**
 * Signs a Windows release with the store's key: java Sign.java keystore password-file alias text-file
 * Prints the certificate's SHA-256 and the signature. The key and its password stay in memory and are never printed.
 */
class Sign {
    public static void main(String[] a) throws Exception {
        char[] password = Files.readString(Path.of(a[1])).strip().toCharArray();
        KeyStore keys = KeyStore.getInstance(Path.of(a[0]).toFile(), password);
        Signature s = Signature.getInstance("SHA256withRSA");
        s.initSign((PrivateKey) keys.getKey(a[2], password));
        s.update(Files.readAllBytes(Path.of(a[3])));
        System.out.println(HexFormat.of().formatHex(MessageDigest.getInstance("SHA-256").digest(keys.getCertificate(a[2]).getEncoded())));
        System.out.println(Base64.getEncoder().encodeToString(s.sign()));
    }
}
