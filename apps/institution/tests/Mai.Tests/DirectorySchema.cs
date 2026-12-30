using Institution.Core.Storage;

internal sealed partial class Fixture
{
    // Proposed indexes and organization-local invalidation. Bench database only.
    // No production migration or startup registration.
    private void InstallDirectoryBench()=>db.Db.Write((c,tx)=>{
        Db.Exec(c,tx,"""
            CREATE INDEX mai_member_seek ON memberships(organization_id,principal_id,role,valid_until);
            CREATE INDEX mai_expiry ON memberships(organization_id,valid_until);
            ALTER TABLE missions ADD COLUMN mai_rank INTEGER GENERATED ALWAYS AS (-priority) VIRTUAL;
            CREATE INDEX mai_work_seek ON missions(organization_id,mai_rank,created_at,id);
            CREATE INDEX mai_live ON jobs(lease_until,json_extract(payload,'$.execution_id'))
                WHERE kind='run_step' AND state='leased' AND lease_owner IS NOT NULL;
            CREATE INDEX mai_open ON missions(organization_id,state,assignee_id);
            CREATE INDEX mai_execution ON executions(mission_id,agent_id);
            CREATE INDEX mai_events ON events(subject_id,type,seq);
            CREATE INDEX mai_grants ON grants(subject_id,action,scope);
            CREATE TABLE mai_directory(org TEXT PRIMARY KEY,revision INTEGER NOT NULL);
            """);
        foreach(var (table,targets) in new (string,string)[]{
            ("memberships","SELECT @.organization_id AS org"),
            ("missions","SELECT @.organization_id AS org"),
            ("mission_deps","SELECT organization_id AS org FROM missions WHERE id=@.mission_id"),
            ("mission_guidance","SELECT organization_id AS org FROM missions WHERE id=@.mission_id"),
            ("jobs","SELECT m.organization_id AS org FROM executions e JOIN missions m ON m.id=e.mission_id WHERE @.kind='run_step' AND e.id=json_extract(@.payload,'$.execution_id')"),
            ("executions","SELECT organization_id AS org FROM missions WHERE id=@.mission_id"),
            ("principals","SELECT organization_id AS org FROM memberships WHERE principal_id=@.id"),
            ("agents","SELECT @.home_org_id AS org"),
            ("participants","SELECT organization_id AS org FROM conversations WHERE id=@.conversation_id"),
            ("conversations","SELECT @.organization_id AS org"),
            ("organizations","SELECT @.id AS org"),
            ("grants","SELECT organization_id AS org FROM memberships WHERE principal_id=@.subject_id")
        })
        foreach(var action in new[]{"INSERT","DELETE","UPDATE"})
        {
            var select=action=="INSERT" ? targets.Replace("@.","NEW.") : action=="DELETE" ? targets.Replace("@.","OLD.") :
                targets.Replace("@.","OLD.")+" UNION "+targets.Replace("@.","NEW.");
            Db.Exec(c,tx,$"""
                CREATE TRIGGER mai_{table}_{action} AFTER {action} ON {table}
                BEGIN
                    INSERT INTO mai_directory(org,revision) SELECT DISTINCT org,1 FROM ({select}) WHERE org IS NOT NULL
                    ON CONFLICT(org) DO UPDATE SET revision=revision+1;
                END;
                """);
        }
        return 0;
    });
}
