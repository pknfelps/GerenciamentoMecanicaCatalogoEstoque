-- Apply in a transaction to an empty database.

CREATE TABLE catalog (
    id UUID PRIMARY KEY,
    description VARCHAR(255) NOT NULL,
    hours DOUBLE PRECISION NOT NULL CHECK (hours > 0 AND hours < 'Infinity'::DOUBLE PRECISION),
    price_per_hour NUMERIC NOT NULL CHECK (price_per_hour > 0 AND price_per_hour < 'Infinity'::NUMERIC),
    active BOOLEAN NOT NULL DEFAULT TRUE
);

CREATE UNIQUE INDEX ux_catalog_active_description ON catalog (description) WHERE active;

CREATE TABLE stock (
    id UUID PRIMARY KEY,
    name VARCHAR(255) NOT NULL,
    brand VARCHAR(255) NOT NULL,
    price NUMERIC NOT NULL CHECK (price > 0 AND price < 'Infinity'::NUMERIC),
    amount INTEGER NOT NULL CHECK (amount >= 0),
    reserved_amount INTEGER NOT NULL DEFAULT 0 CHECK (reserved_amount >= 0),
    active BOOLEAN NOT NULL DEFAULT TRUE,
    CHECK (amount::BIGINT + reserved_amount <= 2147483647)
);

CREATE UNIQUE INDEX ux_stock_active_name_brand ON stock (name, brand) WHERE active;

CREATE TABLE order_reservations (
    order_id UUID PRIMARY KEY,
    status TEXT NOT NULL CHECK (status IN ('EDITABLE', 'LOCKED', 'COMPLETED', 'RELEASED')),
    lock_operation_id UUID,
    CHECK ((status = 'EDITABLE') = (lock_operation_id IS NULL))
);

CREATE TABLE order_reservation_services (
    order_id UUID NOT NULL REFERENCES order_reservations (order_id) ON DELETE RESTRICT,
    service_id UUID NOT NULL REFERENCES catalog (id) ON DELETE RESTRICT,
    quantity INTEGER NOT NULL CHECK (quantity > 0),
    description VARCHAR(255) NOT NULL,
    hours NUMERIC NOT NULL CHECK (hours > 0 AND hours < 'Infinity'::NUMERIC),
    price_per_hour NUMERIC NOT NULL CHECK (price_per_hour > 0 AND price_per_hour < 'Infinity'::NUMERIC),
    PRIMARY KEY (order_id, service_id)
);

CREATE INDEX ix_order_reservation_services_service_id ON order_reservation_services (service_id);

CREATE TABLE order_reservation_materials (
    order_id UUID NOT NULL REFERENCES order_reservations (order_id) ON DELETE RESTRICT,
    material_id UUID NOT NULL REFERENCES stock (id) ON DELETE RESTRICT,
    quantity INTEGER NOT NULL CHECK (quantity > 0),
    name VARCHAR(255) NOT NULL,
    brand VARCHAR(255) NOT NULL,
    unit_price NUMERIC NOT NULL CHECK (unit_price > 0 AND unit_price < 'Infinity'::NUMERIC),
    PRIMARY KEY (order_id, material_id)
);

CREATE INDEX ix_order_reservation_materials_material_id ON order_reservation_materials (material_id);

-- A rejected operation can be recorded even when the reservation did not exist.
CREATE TABLE order_reservation_operations (
    order_id UUID NOT NULL,
    operation_id UUID NOT NULL,
    operation_type TEXT NOT NULL,
    request TEXT NOT NULL,
    result TEXT NOT NULL,
    PRIMARY KEY (order_id, operation_id)
);

-- Confirmations can refer to an external order whose reservation is absent.
-- The outbox and the processed operation are committed with the reservation change, if any.
CREATE TABLE reservation_outbox (
    message_id   UUID PRIMARY KEY,
    order_id     UUID NOT NULL,
    message_type VARCHAR(30) NOT NULL,
    created_at   TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    trace_parent VARCHAR(55) NOT NULL CHECK (
        trace_parent ~ '^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}$'
        AND substring(trace_parent from 4 for 32) <> repeat('0', 32)
        AND substring(trace_parent from 37 for 16) <> repeat('0', 16)),
    payload      JSONB NOT NULL,
    status       TEXT NOT NULL DEFAULT 'PENDING' CHECK (status IN ('PENDING', 'PUBLISHED', 'FAILED')),
    attempt_count INT NOT NULL DEFAULT 0 CHECK (attempt_count BETWEEN 0 AND 5),
    next_attempt_at TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    published_at TIMESTAMPTZ,
    last_error   TEXT,
    CHECK ((status = 'PUBLISHED') = (published_at IS NOT NULL))
);

CREATE INDEX ix_reservation_outbox_pending ON reservation_outbox (next_attempt_at, created_at, message_id)
    WHERE status = 'PENDING';

INSERT INTO stock (id, name, brand, price, amount, reserved_amount)
VALUES ('b03ae302-a3dc-40ba-a7ce-2430a7f0ee5d', 'Óleo de motor', 'Lubrax', 10.99, 10, 0);

INSERT INTO catalog (id, description, hours, price_per_hour)
VALUES ('8dcc551f-5c3a-4746-8f51-a18be6107a2f', 'Troca de Óleo', 1, 20);
