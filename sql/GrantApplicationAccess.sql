-- Run as the schema initializer after Init.sql.
GRANT SELECT, INSERT ON TABLE public.catalog, public.stock, public.order_reservations,
    public.order_reservation_operations TO mecanica_catalogo_estoque_app;
GRANT UPDATE (description, hours, price_per_hour, active) ON TABLE public.catalog
    TO mecanica_catalogo_estoque_app;
GRANT UPDATE (price, amount, reserved_amount, active) ON TABLE public.stock
    TO mecanica_catalogo_estoque_app;
GRANT UPDATE (status, lock_operation_id) ON TABLE public.order_reservations
    TO mecanica_catalogo_estoque_app;
GRANT SELECT, INSERT, DELETE ON TABLE public.order_reservation_services, public.order_reservation_materials
    TO mecanica_catalogo_estoque_app;

GRANT SELECT, INSERT ON TABLE public.reservation_outbox TO mecanica_catalogo_estoque_app;
GRANT UPDATE (status, attempt_count, next_attempt_at, published_at, last_error)
    ON TABLE public.reservation_outbox TO mecanica_catalogo_estoque_app;
