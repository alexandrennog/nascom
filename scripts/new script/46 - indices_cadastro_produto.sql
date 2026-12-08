-- =============================================================================
-- Indices para a impressao de etiquetas (tabela logestoque)
-- =============================================================================
-- Tela Etiquetas E/S lenta:
--
--   logestoque  nao tinha NENHUM indice. Toda etiqueta marcada como impressa
--               (UPDATE ... WHERE produto_cid = ? AND produtoItem_codigoBarras = ?)
--               lia a tabela inteira e travava as linhas lidas; a lista de
--               etiquetas por data tambem lia tudo. A tabela so cresce
--               (uma linha por entrada de estoque), entao piora com o tempo e
--               trava quem esta gravando produto ao mesmo tempo.
--
-- So cria indices (nao mexe em dados). Pode rodar mais de uma vez.
-- Em tabela grande o CREATE INDEX pode levar alguns segundos/minutos:
-- publicar fora do horario de venda. MySQL 5.1+.
-- =============================================================================

DROP PROCEDURE IF EXISTS nc_add_indice;

DELIMITER $$
CREATE PROCEDURE nc_add_indice(IN pTabela VARCHAR(64), IN pIndice VARCHAR(64), IN pColunas VARCHAR(200))
BEGIN
  IF NOT EXISTS (SELECT 1 FROM information_schema.statistics
                  WHERE table_schema = DATABASE() AND table_name = pTabela AND index_name = pIndice) THEN
    SET @nc_sql = CONCAT('ALTER TABLE `', pTabela, '` ADD INDEX `', pIndice, '` (', pColunas, ')');
    PREPARE nc_st FROM @nc_sql;
    EXECUTE nc_st;
    DEALLOCATE PREPARE nc_st;
  END IF;
END$$
DELIMITER ;

-- Etiqueta marcada como impressa / consulta por produto + codigo de barras
CALL nc_add_indice('logestoque', 'idx_logestoque_produto_cb', '`produto_cid`, `produtoItem_codigoBarras`');
-- Lista de etiquetas por periodo (Etiquetas de Entrada)
CALL nc_add_indice('logestoque', 'idx_logestoque_data', '`data`');

DROP PROCEDURE IF EXISTS nc_add_indice;
