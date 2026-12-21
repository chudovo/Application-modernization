package com.example.seminars;

import java.math.BigDecimal;

import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import jakarta.persistence.EntityManager;
import jakarta.persistence.PersistenceContext;

@Service
@Transactional(rollbackFor = BudgetExceededException.class)
public class BudgetService {

    @PersistenceContext
    private EntityManager em;

    public void charge(String costCenter, BigDecimal amount) throws BudgetExceededException {
        int changed = em.createNativeQuery(
                "UPDATE cost_center SET spent = spent + ?1 WHERE code = ?2 AND spent + ?1 <= budget")
                .setParameter(1, amount).setParameter(2, costCenter).executeUpdate();
        if (changed == 0) {
            throw new BudgetExceededException(costCenter);
        }
    }

    public void refund(String costCenter, BigDecimal amount) {
        em.createNativeQuery("UPDATE cost_center SET spent = spent - ?1 WHERE code = ?2")
                .setParameter(1, amount).setParameter(2, costCenter).executeUpdate();
    }
}
