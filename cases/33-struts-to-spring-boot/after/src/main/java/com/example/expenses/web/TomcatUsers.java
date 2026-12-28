package com.example.expenses.web;

import java.io.File;
import java.util.ArrayList;
import java.util.List;

import javax.xml.parsers.DocumentBuilderFactory;

import org.springframework.security.core.userdetails.User;
import org.springframework.security.core.userdetails.UserDetails;
import org.springframework.security.provisioning.InMemoryUserDetailsManager;
import org.w3c.dom.Element;
import org.w3c.dom.NodeList;

/** Reads conf/tomcat-users.xml of the old server, so that everybody keeps the user name, password and roles. */
final class TomcatUsers {

    private TomcatUsers() {
    }

    static InMemoryUserDetailsManager read(String file) throws Exception {
        NodeList entries = DocumentBuilderFactory.newInstance().newDocumentBuilder().parse(new File(file))
                .getElementsByTagName("user");
        List<UserDetails> users = new ArrayList<>();
        for (int i = 0; i < entries.getLength(); i++) {
            Element user = (Element) entries.item(i);
            // The file holds the passwords in plain text; {noop} tells Spring Security exactly that.
            users.add(User.withUsername(user.getAttribute("username"))
                    .password("{noop}" + user.getAttribute("password"))
                    .roles(user.getAttribute("roles").split("\\s*,\\s*")).build());
        }
        return new InMemoryUserDetailsManager(users);
    }
}
