namespace Lims.Infrastructure.Planning;

public static class PlanningWorkflowSchema
{
    public const string Sql="""
        CREATE TABLE planning.execution_workflows (
          id uuid PRIMARY KEY,kind text NOT NULL CHECK(kind IN ('Reanalysis','Revalidation','Reprocess','Subcontract','AwaitingSample')),
          state text NOT NULL DEFAULT 'Open' CHECK(state IN ('Open','Resolved','Cancelled')),
          execution_id uuid NOT NULL REFERENCES planning.executions(id),
          generated_execution_id uuid UNIQUE REFERENCES planning.executions(id),
          reason text NOT NULL,destination text,created_by integer NOT NULL REFERENCES planning.actors(id),
          created_at timestamptz NOT NULL DEFAULT clock_timestamp(),version bigint NOT NULL DEFAULT 0,
          resolution text,resolved_by integer REFERENCES planning.actors(id),resolved_at timestamptz,
          CHECK ((kind IN ('Reanalysis','Revalidation'))=(generated_execution_id IS NOT NULL)),
          CHECK(execution_id IS DISTINCT FROM generated_execution_id));
        CREATE UNIQUE INDEX execution_workflows_one_open ON planning.execution_workflows(execution_id) WHERE state='Open';
        CREATE INDEX execution_workflows_queue ON planning.execution_workflows(kind,state,created_at DESC,id);
        CREATE TABLE planning.workflow_requests (
          id uuid PRIMARY KEY,actor_id integer NOT NULL REFERENCES planning.actors(id),hash text NOT NULL,result jsonb NOT NULL);
        """;
}
