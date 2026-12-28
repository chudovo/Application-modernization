package com.example.expenses.web;

import java.sql.Connection;
import java.sql.Statement;

import javax.servlet.ServletException;

import org.apache.struts.action.ActionServlet;
import org.apache.struts.action.PlugIn;
import org.apache.struts.config.ModuleConfig;
import org.h2.jdbcx.JdbcDataSource;

import com.example.expenses.ClaimDao;

/** Opens the database when the application starts and puts the DAO where the actions find it. */
public class StartupPlugIn implements PlugIn {

    public static final String DAO = "claimDao";

    public void init(ActionServlet servlet, ModuleConfig config) throws ServletException {
        JdbcDataSource dataSource = new JdbcDataSource();
        dataSource.setURL("jdbc:h2:mem:expenses;DB_CLOSE_DELAY=-1");
        try (Connection connection = dataSource.getConnection(); Statement statement = connection.createStatement()) {
            statement.execute("RUNSCRIPT FROM 'classpath:/schema.sql' CHARSET 'UTF-8'");
        } catch (Exception e) {
            throw new ServletException(e);
        }
        servlet.getServletContext().setAttribute(DAO, new ClaimDao(dataSource));
    }

    public void destroy() {
    }
}
