package com.example.seminars;

import java.io.IOException;
import java.io.Reader;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Paths;
import java.security.MessageDigest;
import java.util.HexFormat;
import java.util.Properties;

import org.springframework.beans.factory.annotation.Value;
import org.springframework.security.core.userdetails.User;
import org.springframework.security.core.userdetails.UserDetails;
import org.springframework.security.core.userdetails.UserDetailsService;
import org.springframework.security.core.userdetails.UsernameNotFoundException;
import org.springframework.security.crypto.password.PasswordEncoder;
import org.springframework.stereotype.Component;

/**
 * The users of the old server: application-users.properties and application-roles.properties of WildFly.
 * The file holds HEX(MD5(user:ApplicationRealm:password)), so the passwords cannot be read back,
 * and the users keep them only if the new application checks them the same way.
 */
@Component
public class ServerUsers implements UserDetailsService, PasswordEncoder {

    private static final String REALM = "ApplicationRealm";

    private final Properties users;
    private final Properties roles;

    public ServerUsers(@Value("${seminars.users}") String users, @Value("${seminars.roles}") String roles)
            throws IOException {
        this.users = load(users);
        this.roles = load(roles);
    }

    @Override
    public UserDetails loadUserByUsername(String name) {
        String hash = users.getProperty(name);
        if (hash == null) {
            throw new UsernameNotFoundException(name);
        }
        // The hash depends on the user name, and matches() only sees the password: keep the name next to it.
        return User.withUsername(name).password(name + ":" + hash)
                .roles(roles.getProperty(name, "").split(",")).build();
    }

    @Override
    public boolean matches(CharSequence password, String stored) {
        int colon = stored.lastIndexOf(':');
        String name = stored.substring(0, colon);
        return MessageDigest.isEqual(digest(name + ":" + REALM + ":" + password).getBytes(StandardCharsets.US_ASCII),
                stored.substring(colon + 1).getBytes(StandardCharsets.US_ASCII));
    }

    @Override
    public String encode(CharSequence password) {
        // Spring Security calls this once, for a password nobody has, to make an unknown user take as long as a known one.
        return "-:" + digest("-:" + REALM + ":" + password);
    }

    private static String digest(String text) {
        try {
            return HexFormat.of().formatHex(MessageDigest.getInstance("MD5").digest(text.getBytes(StandardCharsets.UTF_8)));
        } catch (Exception e) {
            throw new IllegalStateException(e);
        }
    }

    private static Properties load(String file) throws IOException {
        Properties properties = new Properties();
        try (Reader reader = Files.newBufferedReader(Paths.get(file))) {
            properties.load(reader);
        }
        return properties;
    }
}
