package com.example.expenses;

import java.sql.Connection;
import java.sql.PreparedStatement;
import java.sql.ResultSet;
import java.sql.SQLException;
import java.sql.Statement;
import java.util.ArrayList;
import java.util.List;

import javax.sql.DataSource;

/** Reads and writes the table CLAIM. Plain JDBC; the same class in every version of the application. */
public class ClaimDao {

    private static final String COLUMNS = "id, number, owner, purpose, cost_centre, project, trip_date, overnight,"
            + " amount, km, status, approved_by, receipt_name";

    private final DataSource dataSource;

    public ClaimDao(DataSource dataSource) {
        this.dataSource = dataSource;
    }

    /** The claims of one employee, or of everybody if owner is null. */
    public List<Claim> list(String owner) {
        String sql = "SELECT " + COLUMNS + " FROM claim" + (owner == null ? "" : " WHERE owner = ?") + " ORDER BY id";
        try (Connection connection = dataSource.getConnection();
             PreparedStatement statement = connection.prepareStatement(sql)) {
            if (owner != null) {
                statement.setString(1, owner);
            }
            List<Claim> claims = new ArrayList<Claim>();
            try (ResultSet rows = statement.executeQuery()) {
                while (rows.next()) {
                    claims.add(read(rows));
                }
            }
            return claims;
        } catch (SQLException e) {
            throw new IllegalStateException(e);
        }
    }

    /** @return the claim, or null */
    public Claim find(int id) {
        try (Connection connection = dataSource.getConnection();
             PreparedStatement statement = connection.prepareStatement("SELECT " + COLUMNS + " FROM claim WHERE id = ?")) {
            statement.setInt(1, id);
            try (ResultSet rows = statement.executeQuery()) {
                return rows.next() ? read(rows) : null;
            }
        } catch (SQLException e) {
            throw new IllegalStateException(e);
        }
    }

    /** Stores a new claim and gives it the next number. */
    public Claim insert(Claim claim, Receipt receipt) {
        String sql = "INSERT INTO claim (owner, purpose, cost_centre, project, trip_date, overnight, amount, km, total,"
                + " status, receipt_name, receipt_type, receipt) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, 'offen', ?, ?, ?)";
        try (Connection connection = dataSource.getConnection()) {
            connection.setAutoCommit(false);
            try (PreparedStatement statement = connection.prepareStatement(sql, Statement.RETURN_GENERATED_KEYS)) {
                statement.setString(1, claim.getOwner());
                statement.setString(2, claim.getPurpose());
                statement.setString(3, claim.getCostCentre());
                statement.setString(4, claim.getProject());
                statement.setDate(5, new java.sql.Date(claim.getTripDate().getTime()));
                statement.setBoolean(6, claim.isOvernight());
                statement.setBigDecimal(7, claim.getAmount());
                statement.setInt(8, claim.getKm());
                statement.setBigDecimal(9, claim.getTotal());
                statement.setString(10, receipt == null ? null : receipt.name);
                statement.setString(11, receipt == null ? null : receipt.type);
                statement.setBytes(12, receipt == null ? null : receipt.bytes);
                statement.executeUpdate();
                try (ResultSet keys = statement.getGeneratedKeys()) {
                    keys.next();
                    claim.setId(keys.getInt(1));
                }
            }
            claim.setNumber(String.format("RK-%04d", claim.getId()));
            claim.setStatus("offen");
            try (PreparedStatement statement = connection.prepareStatement("UPDATE claim SET number = ? WHERE id = ?")) {
                statement.setString(1, claim.getNumber());
                statement.setInt(2, claim.getId());
                statement.executeUpdate();
            }
            connection.commit();
            return claim;
        } catch (SQLException e) {
            throw new IllegalStateException(e);
        }
    }

    public void approve(int id, String approver) {
        try (Connection connection = dataSource.getConnection();
             PreparedStatement statement = connection.prepareStatement(
                     "UPDATE claim SET status = 'genehmigt', approved_by = ? WHERE id = ? AND status = 'offen'")) {
            statement.setString(1, approver);
            statement.setInt(2, id);
            statement.executeUpdate();
        } catch (SQLException e) {
            throw new IllegalStateException(e);
        }
    }

    /** @return the receipt of the claim, or null */
    public Receipt receipt(int id) {
        try (Connection connection = dataSource.getConnection();
             PreparedStatement statement = connection.prepareStatement(
                     "SELECT receipt_name, receipt_type, receipt FROM claim WHERE id = ? AND receipt_name IS NOT NULL")) {
            statement.setInt(1, id);
            try (ResultSet rows = statement.executeQuery()) {
                return rows.next() ? new Receipt(rows.getString(1), rows.getString(2), rows.getBytes(3)) : null;
            }
        } catch (SQLException e) {
            throw new IllegalStateException(e);
        }
    }

    private static Claim read(ResultSet row) throws SQLException {
        Claim claim = new Claim();
        claim.setId(row.getInt("id"));
        claim.setNumber(row.getString("number"));
        claim.setOwner(row.getString("owner"));
        claim.setPurpose(row.getString("purpose"));
        claim.setCostCentre(row.getString("cost_centre"));
        claim.setProject(row.getString("project"));
        claim.setTripDate(row.getDate("trip_date"));
        claim.setOvernight(row.getBoolean("overnight"));
        claim.setAmount(row.getBigDecimal("amount"));
        claim.setKm(row.getInt("km"));
        claim.setStatus(row.getString("status"));
        claim.setApprovedBy(row.getString("approved_by"));
        claim.setReceiptName(row.getString("receipt_name"));
        return claim;
    }
}
